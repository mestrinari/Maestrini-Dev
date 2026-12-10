using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Maestrini.Setup.Core.Contracts;
using Maestrini.Setup.Core.Engine;
using Maestrini.Setup.Core.Progress;
using Maestrini.Setup.Core.StateMachine;
using Maestrini.Setup.Core.Validation;
using Microsoft.Win32;

namespace Maestrini.Setup.Infrastructure;

public sealed class SetupOrchestrator
{
    private const string SessionMutexName = @"Global\MaestriniDev.SetupSession";
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{7D3E6B4F-9C8A-4E21-B5F0-1A4D8E2C6B91}_is1";

    public string LogsDirectory { get; private set; } = string.Empty;

    public async Task<SetupResult> ExecuteAsync(
        InstallPlan plan,
        SetupStateMachine stateMachine,
        Action<ProgressEvent> onProgress)
    {
        var stopwatch = Stopwatch.StartNew();
        var warnings = new List<string>();
        LogsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Maestrini Dev",
            "Setup",
            "Logs",
            plan.SessionId);
        Directory.CreateDirectory(LogsDirectory);

        var logPath = Path.Combine(LogsDirectory, "engine.log");
        var progressPath = Path.Combine(LogsDirectory, "progress.jsonl");
        var resultPath = Path.Combine(LogsDirectory, "result.json");
        string? stagingDir = null;

        using var mutex = new Mutex(false, SessionMutexName);
        if (!mutex.WaitOne(TimeSpan.FromSeconds(1)))
        {
            stateMachine.TransitionTo(SetupState.Failed);
            var blocked = new SetupResult(1, plan.SessionId, plan.Operation.ToString(), "failed", -1, false, false,
                "SETUP-PREFLIGHT-CONCURRENCY", "Já existe outra sessão do instalador Maestrini Dev em andamento.",
                stopwatch.ElapsedMilliseconds, warnings);
            SaveResult(resultPath, blocked);
            return blocked;
        }

        try
        {
            stateMachine.TransitionTo(SetupState.Staging);
            using var verifiedEngine = EnginePackageExtractor.ExtractAndVerify(plan.SessionId, out _);
            var engineExe = verifiedEngine.Name;
            stagingDir = Path.GetDirectoryName(engineExe);

            var args = InstallPlanValidator.BuildInnoArguments(plan, logPath, progressPath);
            stateMachine.TransitionTo(SetupState.Installing);

            var startInfo = new ProcessStartInfo
            {
                FileName = engineExe,
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(engineExe)
            };
            foreach (var arg in args)
                startInfo.ArgumentList.Add(arg);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("SETUP-ENGINE-LAUNCH: Não foi possível iniciar o motor Inno.");
            verifiedEngine.Dispose();

            var reader = new JsonlProgressReader(progressPath);
            while (!process.HasExited)
            {
                DrainProgressEvents(reader, onProgress);
                await Task.Delay(120).ConfigureAwait(false);
            }

            DrainProgressEvents(reader, onProgress);

            var exitCode = process.ExitCode;
            var mapped = EngineExitCodeMapper.Map(exitCode);

            if (mapped.Classification == EngineExitClassification.SucceededPendingVerification)
            {
                stateMachine.TransitionTo(SetupState.Verifying);
                var (verified, verifyMsg) = VerifyInstallation(plan);
                if (!verified)
                {
                    stateMachine.TransitionTo(SetupState.Failed);
                    var failedVerify = new SetupResult(1, plan.SessionId, plan.Operation.ToString(), "failed",
                        exitCode, false, false, "SETUP-VERIFY-POST", verifyMsg, stopwatch.ElapsedMilliseconds, warnings);
                    SaveResult(resultPath, failedVerify);
                    return failedVerify;
                }

                stateMachine.TransitionTo(SetupState.Succeeded);
                var okResult = new SetupResult(1, plan.SessionId, plan.Operation.ToString(), "succeeded",
                    exitCode, false, true, null, null, stopwatch.ElapsedMilliseconds, warnings);
                SaveResult(resultPath, okResult);
                return okResult;
            }

            if (mapped.Classification == EngineExitClassification.RestartRequired)
            {
                var (verified, _) = VerifyInstallation(plan);
                stateMachine.TransitionTo(SetupState.RestartRequired);
                var restartResult = new SetupResult(1, plan.SessionId, plan.Operation.ToString(), "restartRequired",
                    exitCode, true, verified, mapped.ErrorCode, mapped.UserMessage, stopwatch.ElapsedMilliseconds, warnings);
                SaveResult(resultPath, restartResult);
                return restartResult;
            }

            stateMachine.TransitionTo(SetupState.Failed);
            var failResult = new SetupResult(1, plan.SessionId, plan.Operation.ToString(), "failed",
                exitCode, false, false, mapped.ErrorCode, mapped.UserMessage, stopwatch.ElapsedMilliseconds, warnings);
            SaveResult(resultPath, failResult);
            return failResult;
        }
        catch (Exception ex)
        {
            if (!stateMachine.IsTerminal)
                stateMachine.TransitionTo(SetupState.Failed);

            var exResult = new SetupResult(1, plan.SessionId, plan.Operation.ToString(), "failed",
                -1, false, false, "SETUP-ENGINE-EXCEPTION", ex.Message, stopwatch.ElapsedMilliseconds, warnings);
            SaveResult(resultPath, exResult);
            return exResult;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(stagingDir) && Directory.Exists(stagingDir))
            {
                try { Directory.Delete(stagingDir, recursive: true); }
                catch { }
            }

            try { mutex.ReleaseMutex(); }
            catch { }
        }
    }

    public static (bool Ok, string Message) VerifyInstallation(InstallPlan plan)
    {
        var exePath = Path.Combine(plan.Destination, "Maestrini Dev.exe");
        if (!File.Exists(exePath))
            return (false, $"Executável principal não encontrado após instalação: {exePath}");

        using var uninstallKey = Registry.LocalMachine.OpenSubKey(UninstallSubKey);
        if (uninstallKey == null)
            return (false, "Entrada de desinstalação no registro não encontrada após instalação.");

        return (true, "Verificação concluída com sucesso.");
    }

    public static void LaunchInstalledAppNonElevated(string destination)
    {
        var exePath = Path.Combine(destination, "Maestrini Dev.exe");
        if (!File.Exists(exePath))
            return;

        // explorer.exe inicia o processo no token de shell do usuário (não elevado)
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{exePath}\"") { UseShellExecute = true });
    }

    private static void DrainProgressEvents(JsonlProgressReader reader, Action<ProgressEvent> onProgress)
    {
        try
        {
            foreach (var ev in reader.ReadNewEvents())
                onProgress(ev);
        }
        catch
        {
        }
    }

    private static void SaveResult(string resultPath, SetupResult result)
    {
        try
        {
            var json = JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(resultPath, json);
        }
        catch
        {
        }
    }
}

