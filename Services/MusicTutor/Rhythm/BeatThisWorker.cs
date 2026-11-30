using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Rhythm;

internal sealed class BeatThisWorker
{
    private readonly string _script = Path.Combine(AppContext.BaseDirectory, "Tools", "MusicAudio", "track_beats.py");
    private readonly MusicWslConfiguration _configuration = new();

    internal async Task<string> GetIdentityAsync(BeatSource source, CancellationToken token)
    {
        var scriptHash = await StageArtifactStore.HashFileAsync(_script, token).ConfigureAwait(false);
        var versions = await RunAsync(source, ["--describe"], 16 * 1024, TimeSpan.FromSeconds(30), token)
            .ConfigureAwait(false);
        return scriptHash + "\n" + versions;
    }

    internal Task<string> TrackAsync(string audio, string checkpoint, BeatSource source, CancellationToken token) =>
        RunAsync(source, ["--audio", WorkerPath(audio), "--checkpoint", WorkerPath(checkpoint)],
            1024 * 1024, TimeSpan.FromMinutes(10), token);

    internal async Task<BeatCheckpointReport> CheckCheckpointAsync(string checkpoint, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!BeatCheckpointSettings.IsAvailable(checkpoint))
            throw new FileNotFoundException("O checkpoint local .ckpt não foi encontrado.", checkpoint);

        var json = await RunAsync(BeatSource.Direct, ["--check-checkpoint", "--checkpoint", WorkerPath(checkpoint)],
            16 * 1024, TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
        return BeatCheckpointReport.Parse(json);
    }

    private static string WorkerPath(string path) =>
        OperatingSystem.IsWindows() ? MusicWslConfiguration.ConvertWindowsPathToWsl(path) : path;

    private async Task<string> RunAsync(BeatSource source, string[] arguments, int outputLimit, TimeSpan timeout,
        CancellationToken token)
    {
        var start = _configuration.BuildBeatWorkerStartInfo(_script);
        start.ArgumentList.Add("--mode");
        start.ArgumentList.Add(BeatTrackingResult.SourceName(source));
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var output = new MemoryStream();
        try
        {
            await PetProcessRunner.RunAsync(start, Stream.Null, output, outputLimit, "Beat This! local",
                timeout, token, includeErrorDetail: true).ConfigureAwait(false);
        }
        catch (PetProcessExitException error)
        {
            var diagnosis = DescribeEnvironmentFailure(error.Message);
            if (diagnosis is null) throw;
            throw new InvalidOperationException(diagnosis, error);
        }

        return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
    }

    internal static string? DescribeEnvironmentFailure(string message)
    {
        foreach (var line in message.Split('\n'))
        {
            if (line.Contains("WSL", StringComparison.Ordinal)
                && line.Contains("execvpe(", StringComparison.Ordinal)
                && line.Contains("No such file or directory", StringComparison.Ordinal))
                return "O WSL não conseguiu iniciar o Python do Beat This!. Confira MAESTRINI_BEAT_THIS_PYTHON "
                    + "e se o executável existe na distribuição e no usuário WSL configurados.";

            const string missingModule = "ModuleNotFoundError: No module named '";
            var marker = line.IndexOf(missingModule, StringComparison.Ordinal);
            if (marker < 0)
            {
                const string missingDistribution = "PackageNotFoundError: No package metadata was found for ";
                var distribution = line.IndexOf(missingDistribution, StringComparison.Ordinal);
                if (distribution < 0) continue;

                var package = line[(distribution + missingDistribution.Length)..].Trim();
                if (package.Length is > 0 and <= 100
                    && package.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-'))
                    return MissingDependency("pacote", package);

                continue;
            }

            var start = marker + missingModule.Length;
            var end = line.IndexOf('\'', start);
            if (end <= start) continue;

            var module = line[start..end];
            if (module.Length <= 100 && module.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.'))
                return MissingDependency("módulo", module);
        }

        return null;
    }

    private static string MissingDependency(string kind, string name) =>
        $"O {kind} Python '{name}' está ausente no ambiente do Beat This!. "
        + "Instale a dependência no mesmo Python usado pelo Panda (MAESTRINI_BEAT_THIS_PYTHON).";
}

internal sealed record BeatCheckpointReport(int SchemaVersion, string Device, string BeatThisVersion, string TorchVersion)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static BeatCheckpointReport Parse(string json)
    {
        var report = JsonSerializer.Deserialize<BeatCheckpointReport>(json, Options);
        if (report is null || report.SchemaVersion != 1 || report.Device != "cpu"
            || string.IsNullOrWhiteSpace(report.BeatThisVersion) || string.IsNullOrWhiteSpace(report.TorchVersion))
            throw new InvalidDataException("O Beat This! retornou um diagnóstico incompatível.");
        return report;
    }
}
