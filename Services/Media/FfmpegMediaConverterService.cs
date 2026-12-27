using System.Diagnostics;
using System.Globalization;
using System.IO;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.Media;

public enum MediaFormatKind
{
    Audio,
    Video
}

public sealed record MediaOutputFormat(
    string Extension,
    string Label,
    MediaFormatKind Kind,
    string Filter);

public enum MediaQualityPreset
{
    Max,
    High,
    Balanced,
    Compact
}

public enum MediaConversionPreset
{
    Custom,
    WavToMp3Max,
    AudioToWav,
    VideoToMp3Max,
    VideoToWav44100Mono,
    VideoConvert
}

public sealed record MediaPresetDefinition(
    MediaConversionPreset Id,
    string Label,
    string OutputExtension,
    bool ExtractAudioOnly,
    int? SampleRateHz,
    int? Channels,
    MediaQualityPreset Quality);

public sealed record MediaConversionRequest(
    string InputPath,
    string OutputPath,
    string OutputExtension,
    bool ExtractAudioOnly = false,
    int? SampleRateHz = null,
    int? Channels = null,
    MediaQualityPreset Quality = MediaQualityPreset.Max);

/// <summary>
/// Serviço de conversão de áudio e vídeo usando o binário FFmpeg local embarcado em Tools\FFmpeg\ffmpeg.exe.
/// </summary>
public static class FfmpegMediaConverterService
{
    private static readonly TimeSpan ConversionTimeout = TimeSpan.FromMinutes(30);

    public static IReadOnlyList<MediaOutputFormat> OutputFormats { get; } =
    [
        new("wav", "WAV — PCM sem compressão", MediaFormatKind.Audio, "Áudio WAV (*.wav)|*.wav"),
        new("mp3", "MP3 — MPEG Audio", MediaFormatKind.Audio, "Áudio MP3 (*.mp3)|*.mp3"),
        new("m4a", "M4A — AAC", MediaFormatKind.Audio, "Áudio M4A (*.m4a)|*.m4a"),
        new("flac", "FLAC — Lossless", MediaFormatKind.Audio, "Áudio FLAC (*.flac)|*.flac"),
        new("ogg", "OGG — Vorbis", MediaFormatKind.Audio, "Áudio OGG (*.ogg)|*.ogg"),
        new("opus", "OPUS — Alta eficiência", MediaFormatKind.Audio, "Áudio OPUS (*.opus)|*.opus"),
        new("aac", "AAC — Raw ADTS", MediaFormatKind.Audio, "Áudio AAC (*.aac)|*.aac"),
        new("wma", "WMA — Windows Media", MediaFormatKind.Audio, "Áudio WMA (*.wma)|*.wma"),
        new("mp4", "MP4 — H.264 + AAC", MediaFormatKind.Video, "Vídeo MP4 (*.mp4)|*.mp4"),
        new("mkv", "MKV — Matroska", MediaFormatKind.Video, "Vídeo MKV (*.mkv)|*.mkv"),
        new("webm", "WEBM — VP9 + Opus", MediaFormatKind.Video, "Vídeo WEBM (*.webm)|*.webm"),
        new("mov", "MOV — QuickTime", MediaFormatKind.Video, "Vídeo MOV (*.mov)|*.mov"),
        new("avi", "AVI — Vídeo clássico", MediaFormatKind.Video, "Vídeo AVI (*.avi)|*.avi"),
        new("wmv", "WMV — Windows Media Video", MediaFormatKind.Video, "Vídeo WMV (*.wmv)|*.wmv"),
        new("gif", "GIF — Animação sem áudio", MediaFormatKind.Video, "GIF animado (*.gif)|*.gif")
    ];

    public static IReadOnlyList<MediaPresetDefinition> Presets { get; } =
    [
        new(MediaConversionPreset.Custom, "Personalizado (usar seletores abaixo)", "mp3", true, null, null, MediaQualityPreset.Max),
        new(MediaConversionPreset.WavToMp3Max, "WAV → MP3 (qualidade máxima · -q:a 0)", "mp3", true, null, null, MediaQualityPreset.Max),
        new(MediaConversionPreset.AudioToWav, "MP3 / M4A / Áudio → WAV", "wav", true, null, null, MediaQualityPreset.Max),
        new(MediaConversionPreset.VideoToMp3Max, "Vídeo → Extrair MP3 (-vn -q:a 0)", "mp3", true, null, null, MediaQualityPreset.Max),
        new(MediaConversionPreset.VideoToWav44100Mono, "Vídeo → Extrair WAV 44.1 kHz Mono (-vn -ar 44100 -ac 1)", "wav", true, 44100, 1, MediaQualityPreset.Max),
        new(MediaConversionPreset.VideoConvert, "Vídeo → Converter formato de vídeo", "mp4", false, null, null, MediaQualityPreset.High)
    ];

    public const string InputDialogFilter =
        "Áudio e Vídeo (*.wav;*.mp3;*.m4a;*.flac;*.ogg;*.opus;*.aac;*.wma;*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.flv;*.ts)|" +
        "*.wav;*.mp3;*.m4a;*.flac;*.ogg;*.opus;*.aac;*.wma;*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.flv;*.ts|" +
        "Áudio (*.wav;*.mp3;*.m4a;*.flac;*.ogg;*.opus;*.aac;*.wma)|*.wav;*.mp3;*.m4a;*.flac;*.ogg;*.opus;*.aac;*.wma|" +
        "Vídeo (*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.flv;*.ts)|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.wmv;*.flv;*.ts|" +
        "Todos os arquivos (*.*)|*.*";

    public static MediaOutputFormat FindFormat(string extension)
    {
        var ext = (extension ?? "").Trim().TrimStart('.').ToLowerInvariant();
        return OutputFormats.FirstOrDefault(f => f.Extension == ext)
            ?? throw new NotSupportedException($"Formato de saída não suportado: '{extension}'.");
    }

    private static bool IsFfmpegExecutable(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return stream.ReadByte() == 'M' && stream.ReadByte() == 'Z';
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public static string? ResolveFfmpegPath()
    {
        var env = Environment.GetEnvironmentVariable("MAESTRINI_FFMPEG_PATH");
        if (!string.IsNullOrWhiteSpace(env) && IsFfmpegExecutable(env.Trim()))
            return Path.GetFullPath(env.Trim());

        var appLocal = Path.Combine(AppContext.BaseDirectory, "Tools", "FFmpeg", "ffmpeg.exe");
        if (IsFfmpegExecutable(appLocal))
            return appLocal;

        var cwdLocal = Path.Combine(Directory.GetCurrentDirectory(), "Tools", "FFmpeg", "ffmpeg.exe");
        if (IsFfmpegExecutable(cwdLocal))
            return cwdLocal;

        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (IsFfmpegExecutable(candidate))
                    return candidate;
            }
        }

        return null;
    }

    public static async Task<(bool Ok, string Detail)> VerifyExecutableAsync(string? ffmpegPath = null, CancellationToken cancellationToken = default)
    {
        var resolved = string.IsNullOrWhiteSpace(ffmpegPath)
            ? ResolveFfmpegPath()
            : (IsFfmpegExecutable(ffmpegPath.Trim()) ? Path.GetFullPath(ffmpegPath.Trim()) : null);
        if (resolved is null)
            return (false, "Executável FFmpeg válido não encontrado (verifique se o arquivo Git LFS foi materializado).");

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var start = new ProcessStartInfo(resolved, "-version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(start);
            if (process is null)
                return (false, $"Não foi possível iniciar {resolved}.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync(linked.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(linked.Token);
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            var stdout = (await stdoutTask.ConfigureAwait(false)).Trim();
            var stderr = (await stderrTask.ConfigureAwait(false)).Trim();

            if (process.ExitCode == 0 && stdout.Contains("ffmpeg version", StringComparison.OrdinalIgnoreCase))
            {
                var firstLine = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? resolved;
                return (true, firstLine);
            }

            var detail = string.IsNullOrWhiteSpace(stderr) ? $"FFmpeg saiu com código {process.ExitCode}." : stderr;
            return (false, detail);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            return (false, $"Falha ao executar FFmpeg ({resolved}): {error.Message}");
        }
    }

    public static string[] BuildArguments(MediaConversionRequest request) =>
        BuildArguments(request, request.OutputPath);

    internal static string[] BuildArguments(MediaConversionRequest request, string targetOutputPath)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.InputPath))
            throw new ArgumentException("Selecione um arquivo de entrada.", nameof(request));
        if (string.IsNullOrWhiteSpace(targetOutputPath))
            throw new ArgumentException("Informe o caminho do arquivo de saída.", nameof(request));

        var inputFull = Path.GetFullPath(request.InputPath);
        var outputFull = Path.GetFullPath(targetOutputPath);
        if (string.Equals(inputFull, Path.GetFullPath(request.OutputPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("O arquivo de saída não pode sobrescrever o arquivo de entrada.");

        var format = FindFormat(request.OutputExtension);
        var args = new List<string>
        {
            "-y",
            "-nostdin",
            "-hide_banner",
            "-loglevel",
            "error",
            "-i",
            inputFull
        };

        var audioOnly = format.Kind == MediaFormatKind.Audio || request.ExtractAudioOnly;
        if (format.Extension == "gif")
        {
            args.Add("-an");
        }
        else if (audioOnly)
        {
            args.Add("-vn");
        }

        if (format.Kind == MediaFormatKind.Audio)
        {
            AppendAudioCodecAndQuality(args, format.Extension, request.Quality);
            if (request.SampleRateHz is int sr and > 0)
            {
                args.Add("-ar");
                args.Add(sr.ToString(CultureInfo.InvariantCulture));
            }
            if (request.Channels is int ch and > 0)
            {
                args.Add("-ac");
                args.Add(ch.ToString(CultureInfo.InvariantCulture));
            }
        }
        else
        {
            AppendVideoCodecAndQuality(args, format.Extension, request.Quality, request.ExtractAudioOnly);
            if (!request.ExtractAudioOnly && format.Extension != "gif")
            {
                if (request.SampleRateHz is int sr and > 0)
                {
                    args.Add("-ar");
                    args.Add(sr.ToString(CultureInfo.InvariantCulture));
                }
                if (request.Channels is int ch and > 0)
                {
                    args.Add("-ac");
                    args.Add(ch.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        args.Add(outputFull);
        return [.. args];
    }

    private static void AppendAudioCodecAndQuality(List<string> args, string ext, MediaQualityPreset quality)
    {
        switch (ext)
        {
            case "wav":
                // Mantém o fluxo limpo (ex.: ffmpeg -i entrada.mp3 saida.wav ou com -ar/-ac).
                break;
            case "mp3":
                if (quality == MediaQualityPreset.Max)
                {
                    args.Add("-q:a");
                    args.Add("0");
                }
                else
                {
                    args.Add("-b:a");
                    args.Add(quality switch
                    {
                        MediaQualityPreset.High => "320k",
                        MediaQualityPreset.Balanced => "192k",
                        _ => "128k"
                    });
                }
                break;
            case "m4a":
            case "aac":
                args.Add("-c:a");
                args.Add("aac");
                args.Add("-b:a");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "320k",
                    MediaQualityPreset.High => "256k",
                    MediaQualityPreset.Balanced => "192k",
                    _ => "128k"
                });
                break;
            case "flac":
                args.Add("-c:a");
                args.Add("flac");
                break;
            case "ogg":
                args.Add("-c:a");
                args.Add("libvorbis");
                args.Add("-q:a");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "9",
                    MediaQualityPreset.High => "7",
                    MediaQualityPreset.Balanced => "5",
                    _ => "3"
                });
                break;
            case "opus":
                args.Add("-c:a");
                args.Add("libopus");
                args.Add("-b:a");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "256k",
                    MediaQualityPreset.High => "192k",
                    MediaQualityPreset.Balanced => "128k",
                    _ => "96k"
                });
                break;
            case "wma":
                args.Add("-c:a");
                args.Add("wmav2");
                args.Add("-b:a");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "320k",
                    MediaQualityPreset.High => "256k",
                    MediaQualityPreset.Balanced => "192k",
                    _ => "128k"
                });
                break;
        }
    }

    private static void AppendVideoCodecAndQuality(List<string> args, string ext, MediaQualityPreset quality, bool extractAudioOnly)
    {
        if (extractAudioOnly || ext == "gif")
            return;

        switch (ext)
        {
            case "mp4":
            case "mkv":
            case "mov":
                args.Add("-c:v");
                args.Add("libx264");
                args.Add("-crf");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "16",
                    MediaQualityPreset.High => "19",
                    MediaQualityPreset.Balanced => "23",
                    _ => "27"
                });
                args.Add("-preset");
                args.Add("medium");
                args.Add("-c:a");
                args.Add("aac");
                args.Add("-b:a");
                args.Add(quality == MediaQualityPreset.Compact ? "128k" : "192k");
                break;
            case "webm":
                args.Add("-c:v");
                args.Add("libvpx-vp9");
                args.Add("-crf");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "20",
                    MediaQualityPreset.High => "24",
                    MediaQualityPreset.Balanced => "30",
                    _ => "34"
                });
                args.Add("-b:v");
                args.Add("0");
                args.Add("-c:a");
                args.Add("libopus");
                break;
            case "avi":
                args.Add("-c:v");
                args.Add("mpeg4");
                args.Add("-q:v");
                args.Add(quality switch
                {
                    MediaQualityPreset.Max => "2",
                    MediaQualityPreset.High => "3",
                    MediaQualityPreset.Balanced => "5",
                    _ => "7"
                });
                args.Add("-c:a");
                args.Add("libmp3lame");
                args.Add("-q:a");
                args.Add("2");
                break;
            case "wmv":
                args.Add("-c:v");
                args.Add("wmv2");
                args.Add("-c:a");
                args.Add("wmav2");
                break;
        }
    }

    public static string FormatCommandPreview(MediaConversionRequest request)
    {
        var input = string.IsNullOrWhiteSpace(request.InputPath) ? "entrada" : Path.GetFileName(request.InputPath);
        var ext = (request.OutputExtension ?? "mp3").Trim().TrimStart('.').ToLowerInvariant();
        var output = string.IsNullOrWhiteSpace(request.OutputPath) ? $"saida.{ext}" : Path.GetFileName(request.OutputPath);
        var previewArgs = BuildArguments(request with { InputPath = input, OutputPath = output })
            .SkipWhile(a => a is "-y" or "-nostdin" or "-hide_banner" or "-loglevel" or "error");
        return "ffmpeg " + string.Join(" ", previewArgs.Select(a => a.Contains(' ') ? $"\"{a}\"" : a));
    }

    public static async Task<string> ConvertAsync(MediaConversionRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!File.Exists(request.InputPath))
            throw new FileNotFoundException("Arquivo de entrada não encontrado.", request.InputPath);

        var ffmpeg = ResolveFfmpegPath()
            ?? throw new FileNotFoundException("FFmpeg não encontrado em Tools\\FFmpeg\\ffmpeg.exe nem no PATH do sistema.");

        var outputFull = Path.GetFullPath(request.OutputPath);
        var outputDir = Path.GetDirectoryName(outputFull)!;
        Directory.CreateDirectory(outputDir);

        var ext = FindFormat(request.OutputExtension).Extension;
        var tempOutput = Path.Combine(outputDir, $".panda-conv-{Guid.NewGuid():N}.{ext}");
        var args = BuildArguments(request, tempOutput);

        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        try
        {
            await PetProcessRunner.RunAsync(start, Stream.Null, Stream.Null, 64 * 1024, "FFmpeg",
                ConversionTimeout, token, includeErrorDetail: true, retainErrorTailOnly: true).ConfigureAwait(false);

            if (!File.Exists(tempOutput) || new FileInfo(tempOutput).Length == 0)
                throw new InvalidDataException("O FFmpeg concluiu sem gerar um arquivo de saída válido.");

            File.Move(tempOutput, outputFull, overwrite: true);
            return outputFull;
        }
        finally
        {
            try
            {
                if (File.Exists(tempOutput))
                    File.Delete(tempOutput);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Limpeza de arquivo temporário FFmpeg: {error.Message}");
            }
        }
    }
}

