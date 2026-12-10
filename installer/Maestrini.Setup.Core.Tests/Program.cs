using System.Diagnostics;
using Maestrini.Setup.Core.Contracts;
using Maestrini.Setup.Core.Engine;
using Maestrini.Setup.Core.Progress;
using Maestrini.Setup.Core.Security;
using Maestrini.Setup.Core.StateMachine;
using Maestrini.Setup.Core.Validation;

if (args is ["--close-probe"])
{
    Console.WriteLine("ready");
    Console.ReadLine();
    return;
}

TestStateMachine();
TestTasksAndArguments();
await TestGracefulAppCloseAsync();
TestDestinationPolicies();
TestExitCodeMapper();
TestJsonlProgressReader();
TestPackageIntegrityVerifier();

Console.WriteLine("PASS: todos os testes de Maestrini.Setup.Core concluídos com sucesso.");

static void TestStateMachine()
{
    var sm = new SetupStateMachine();
    sm.TransitionTo(SetupState.Preflight);
    sm.TransitionTo(SetupState.Configuring);
    sm.TransitionTo(SetupState.Ready);
    sm.TransitionTo(SetupState.Configuring); // voltar permitido
    sm.TransitionTo(SetupState.Ready);
    sm.TransitionTo(SetupState.Staging);
    sm.TransitionTo(SetupState.Installing);
    sm.TransitionTo(SetupState.Verifying);
    sm.TransitionTo(SetupState.Succeeded);
    Check(sm.IsTerminal, "Succeeded deve ser estado terminal.");

    var threwTerminal = false;
    try { sm.TransitionTo(SetupState.Configuring); }
    catch (InvalidOperationException) { threwTerminal = true; }
    Check(threwTerminal, "Não pode sair de estado terminal.");

    var sm2 = new SetupStateMachine();
    var threwInvalid = false;
    try { sm2.TransitionTo(SetupState.Installing); }
    catch (InvalidOperationException) { threwInvalid = true; }
    Check(threwInvalid, "Não pode pular direto de Initializing para Installing.");

    Console.WriteLine("PASS: máquina de estados (UT-01).");
}

static void TestTasksAndArguments()
{
    var emptyPlan = new InstallPlan(1, "s1", SetupOperation.Install, "1.0.0", @"C:\Program Files\Maestrini Dev", Array.Empty<string>(), false);
    var argsEmpty = InstallPlanValidator.BuildInnoArguments(emptyPlan, @"C:\Temp\engine.log", @"C:\Temp\progress.jsonl");
    Check(argsEmpty.Contains("/TASKS="), "Seleção vazia deve emitir /TASKS= explícito.");
    Check(argsEmpty.Contains("/ALLUSERS"), "Escopo admin deve emitir /ALLUSERS.");

    var dupPlan = new InstallPlan(1, "s2", SetupOperation.Upgrade, "1.0.0", @"C:\Program Files\Maestrini Dev",
        ["desktopicon", "DESKTOPICON", "registerassoc", "contextmenu"], true);
    var argsDup = InstallPlanValidator.BuildInnoArguments(dupPlan, @"C:\Temp\engine.log", @"C:\Temp\progress.jsonl");
    Check(argsDup.Contains("/TASKS=desktopicon,registerassoc,contextmenu"), "Tarefas devem ser normalizadas e deduplicadas.");
    Check(argsDup.Contains("/NOCLOSEAPPLICATIONS") && argsDup.Contains("/NORESTARTAPPLICATIONS"),
        "O motor de upgrade deve respeitar o fechamento solicitado pelo aplicativo.");

    var invalidPlan = emptyPlan with { Tasks = ["unknown_task"] };
    Check(InstallPlanValidator.Validate(invalidPlan).Count > 0, "Tarefa desconhecida deve ser bloqueada.");

    Console.WriteLine("PASS: tarefas e argumentos Inno (UT-02).");
}

static async Task TestGracefulAppCloseAsync()
{
    var requests = 0;
    await GracefulAppClose.RequestAsync(() => { requests++; return false; },
        _ => throw new InvalidOperationException("Uma janela indisponível não deve iniciar espera ou encerramento."),
        CancellationToken.None);
    Check(requests == 1, "Sem janela disponível, o instalador deve enviar apenas um pedido.");

    var processExit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var deadline = new CancellationTokenSource();
    var closing = GracefulAppClose.RequestAsync(() => { requests++; return true; },
        processExit.Task.WaitAsync, deadline.Token);
    Check(!closing.IsCompleted, "Um pedido entregue não significa que o aplicativo fechou.");
    deadline.Cancel();
    await closing.WaitAsync(TimeSpan.FromSeconds(5));
    Check(requests == 2 && !processExit.Task.IsCompleted,
        "Vencido o prazo com o aplicativo aberto, o instalador deve parar de esperar sem forçar o fechamento.");

    var retry = GracefulAppClose.RequestAsync(() => true, processExit.Task.WaitAsync, CancellationToken.None);
    processExit.SetResult();
    await retry.WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine("PASS: upgrade aguarda fechamento normal e respeita aplicação ainda aberta.");

    var executable = Environment.ProcessPath ?? throw new InvalidOperationException("Executável de teste indisponível.");
    var start = new ProcessStartInfo(executable)
    {
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true
    };
    if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(typeof(Program).Assembly.Location);
    start.ArgumentList.Add("--close-probe");
    using var headless = Process.Start(start) ?? throw new InvalidOperationException("Processo de teste indisponível.");
    using var input = headless.StandardInput;
    Check(await headless.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)) == "ready",
        "O processo sem janela deve estar pronto antes do pedido de fechamento.");
    using var headlessDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    await GracefulAppClose.RequestAsync(headless, headlessDeadline.Token);
    Check(!headless.HasExited, "O instalador deve deixar o processo sem janela em execução.");
    input.Close();
    await headless.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    Console.WriteLine("PASS: processo sem janela permanece aberto até sua saída normal.");
}

static void TestDestinationPolicies()
{
    string[] invalidPaths =
    [
        "",
        "relativo\\pasta",
        @"\\servidor\compartilhamento\pasta",
        @"C:\",
        Environment.GetFolderPath(Environment.SpecialFolder.Windows)
    ];

    foreach (var bad in invalidPaths)
    {
        var plan = new InstallPlan(1, "s3", SetupOperation.Install, "1.0.0", bad, Array.Empty<string>(), false);
        Check(InstallPlanValidator.Validate(plan).Count > 0, $"Destino proibido deveria falhar: '{bad}'.");
    }

    var unicodePlan = new InstallPlan(1, "s4", SetupOperation.Install, "1.0.0", @"C:\Programas\Maestrini Dev — Versão 1", ["desktopicon"], false);
    Check(InstallPlanValidator.Validate(unicodePlan).Count == 0, "Caminho válido com espaço e Unicode deve passar.");

    Console.WriteLine("PASS: validação de caminhos de destino (UT-03).");
}

static void TestExitCodeMapper()
{
    Check(EngineExitCodeMapper.Map(0).Classification == EngineExitClassification.SucceededPendingVerification, "0");
    Check(EngineExitCodeMapper.Map(3010).Classification == EngineExitClassification.RestartRequired, "3010");
    Check(EngineExitCodeMapper.Map(1223).Classification == EngineExitClassification.UacDenied, "1223");
    Check(EngineExitCodeMapper.Map(4).Classification == EngineExitClassification.FatalInstallError, "4");
    Check(EngineExitCodeMapper.Map(999).Classification == EngineExitClassification.Unknown, "999");
    Console.WriteLine("PASS: mapeamento de códigos de saída (UT-04).");
}

static void TestJsonlProgressReader()
{
    var tempDir = Directory.CreateTempSubdirectory("maestrini-setup-progress-");
    try
    {
        var path = Path.Combine(tempDir.FullName, "progress.jsonl");
        var reader = new JsonlProgressReader(path);

        // Escrita fragmentada sem \n
        File.WriteAllText(path, "{\"schemaVersion\":1,\"sequence\":1,\"type\":\"progress\"");
        Check(reader.ReadNewEvents().Count == 0, "Linha incompleta sem newline não deve ser emitida.");

        // Completa linha 1 + linha 2 duplicada + linha 3 válida
        File.AppendAllText(path, ",\"phase\":\"install\",\"current\":250,\"maximum\":1000,\"message\":\"ok\"}\n");
        File.AppendAllText(path, "{\"schemaVersion\":1,\"sequence\":1,\"type\":\"progress\",\"phase\":\"install\",\"current\":100,\"maximum\":1000}\n");
        File.AppendAllText(path, "{\"schemaVersion\":1,\"sequence\":2,\"type\":\"progress\",\"phase\":\"install\",\"current\":1200,\"maximum\":1000}\n");

        var events = reader.ReadNewEvents();
        Check(events.Count == 2, "Deve retornar apenas sequências crescentes (1 e 2).");
        Check(JsonlProgressReader.ComputePercent(events[0].Current, events[0].Maximum) == 25.0, "25% esperado.");
        Check(JsonlProgressReader.ComputePercent(events[1].Current, events[1].Maximum) == 100.0, "Clamp máximo 100%.");
        Check(JsonlProgressReader.ComputePercent(-5, 100) == 0.0, "Negativo vira 0%.");
        Check(JsonlProgressReader.ComputePercent(10, 0) is null, "Máximo <= 0 vira indeterminado (null).");

        // Simula lock exclusivo temporário do motor Inno durante escrita
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Check(reader.ReadNewEvents().Count == 0, "Lock exclusivo não deve lançar exceção.");
        }

        File.AppendAllText(path, "{\"schemaVersion\":1,\"sequence\":3,\"type\":\"engineCompleted\",\"phase\":\"done\",\"current\":100,\"maximum\":100}\n");
        var afterUnlock = reader.ReadNewEvents();
        Check(afterUnlock.Count == 1 && afterUnlock[0].Sequence == 3, "Após liberar o lock, novos eventos devem ser lidos.");

        Console.WriteLine("PASS: leitura incremental JSONL de progresso (UT-05).");
    }
    finally
    {
        tempDir.Delete(recursive: true);
    }
}

static void TestPackageIntegrityVerifier()
{
    var tempDir = Directory.CreateTempSubdirectory("maestrini-setup-hash-");
    try
    {
        var file = Path.Combine(tempDir.FullName, "engine.bin");
        File.WriteAllBytes(file, "conteudo-do-motor-v1"u8.ToArray());
        var hash = PackageIntegrityVerifier.ComputeSha256Hex(file);

        Check(PackageIntegrityVerifier.VerifySha256(file, hash), "Hash válido deve confirmar.");
        File.WriteAllBytes(file, "conteudo-adulterado"u8.ToArray());
        Check(!PackageIntegrityVerifier.VerifySha256(file, hash), "Arquivo adulterado deve ser rejeitado.");
        Check(PackageIntegrityVerifier.ExpectedThumbprint == "FEA0BA91240C642FD1372E295B28B9D52884CED7", "Thumbprint configurado.");

        Console.WriteLine("PASS: integridade SHA-256 e metadados de certificado (UT-06).");
    }
    finally
    {
        tempDir.Delete(recursive: true);
    }
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException("FALHA: " + message);
}

