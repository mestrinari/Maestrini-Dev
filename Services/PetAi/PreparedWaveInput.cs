using System;
using System.IO;
using System.Threading;
using NAudio.Wave;

namespace MaestriniDev.Services.PetAi;

internal sealed class PreparedWaveInput : IDisposable
{
    internal const long MaximumFileBytes = 256L * 1024 * 1024;
    internal static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(15);
    private static readonly WaveFormat WhisperFormat = new(16000, 16, 1);
    private readonly FileStream? _original;
    private readonly string? _temporary;

    public string Path { get; }

    private PreparedWaveInput(string path, FileStream? original, string? temporary)
    {
        Path = path;
        _original = original;
        _temporary = temporary;
    }

    public static FileStream OpenForTranscription(string path, CancellationToken cancellationToken) =>
        OpenForTranscription(path, cancellationToken, out _);

    internal static FileStream OpenForTranscription(string path, CancellationToken cancellationToken, out double audioSeconds)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = File.OpenRead(path);
        try
        {
            using var reader = OpenReader(input);
            audioSeconds = reader.TotalTime.TotalSeconds;
            input.Position = 0;
            return input;
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public static PreparedWaveInput PrepareForWhisper(string source, CancellationToken cancellationToken,
        string? temporaryDirectory = null, Func<WaveFileReader, IWaveProvider>? createResampler = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = File.OpenRead(source);
        string? temporary = null;
        bool keepOriginal = false;
        try
        {
            using var reader = OpenReader(input);
            var format = reader.WaveFormat;
            if (format.Encoding == WaveFormatEncoding.Pcm && format.SampleRate == 16000 &&
                format.BitsPerSample == 16 && format.Channels == 1)
            {
                keepOriginal = true;
                return new PreparedWaveInput(source, input, temporary: null);
            }

            cancellationToken.ThrowIfCancellationRequested();
            temporary = System.IO.Path.Combine(temporaryDirectory ?? System.IO.Path.GetTempPath(),
                $"maestrini-{Guid.NewGuid():N}.wav");
            var resampler = createResampler?.Invoke(reader) ?? new MediaFoundationResampler(reader, WhisperFormat);
            using var disposableResampler = resampler as IDisposable;
            if (!WhisperFormat.Equals(resampler.WaveFormat))
                throw new InvalidDataException("O conversor não retornou áudio no formato esperado pelo Whisper.");

            var buffer = new byte[32768];
            var maximumBytes = (long)(WhisperFormat.AverageBytesPerSecond * MaximumDuration.TotalSeconds);
            long bytesWritten = 0;
            using (var writer = new WaveFileWriter(temporary, WhisperFormat))
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int read = resampler.Read(buffer, 0, buffer.Length);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (read == 0)
                        break;
                    if (read < 0 || read > buffer.Length)
                        throw new InvalidDataException("O conversor retornou um bloco de áudio inválido.");
                    if (read > maximumBytes - bytesWritten)
                        throw new InvalidDataException("O áudio convertido excede o limite de 15 minutos.");

                    writer.Write(buffer, 0, read);
                    bytesWritten += read;
                }

                if (bytesWritten == 0)
                    throw new InvalidDataException("A conversão não gerou áudio para transcrever.");
                if (bytesWritten % WhisperFormat.BlockAlign != 0)
                    throw new InvalidDataException("O áudio convertido termina com um quadro de áudio incompleto.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new PreparedWaveInput(temporary, original: null, temporary: temporary);
        }
        catch
        {
            DeleteTemporary(temporary);
            throw;
        }
        finally
        {
            if (!keepOriginal)
                input.Dispose();
        }
    }

    private static WaveFileReader OpenReader(FileStream input)
    {
        if (input.Length > MaximumFileBytes)
            throw new InvalidDataException("O WAV excede o limite de 256 MiB.");

        WaveFileReader reader;
        try { reader = new WaveFileReader(input); }
        catch (Exception error) when (error is FormatException or EndOfStreamException or InvalidDataException
            or DivideByZeroException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("O cabeçalho do WAV está inválido ou incompleto.", error);
        }

        try
        {
            var format = reader.WaveFormat;
            if (reader.Length <= 0 || reader.Length > input.Length - input.Position)
                throw new InvalidDataException("O WAV está vazio ou incompleto.");
            if (format.AverageBytesPerSecond <= 0 || format.BlockAlign <= 0 || format.SampleRate <= 0 || format.Channels <= 0)
                throw new InvalidDataException("O cabeçalho do WAV contém parâmetros de áudio inválidos.");

            if (format.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat)
            {
                var sampleBytes = (format.BitsPerSample + 7) / 8;
                if (sampleBytes <= 0 || format.BlockAlign != sampleBytes * format.Channels ||
                    format.AverageBytesPerSecond != (long)format.SampleRate * format.BlockAlign)
                    throw new InvalidDataException("O cabeçalho do WAV contém parâmetros de áudio incompatíveis.");
                if (reader.Length % format.BlockAlign != 0)
                    throw new InvalidDataException("O WAV termina com um quadro de áudio incompleto.");
            }

            if (reader.TotalTime > MaximumDuration)
                throw new InvalidDataException("O WAV excede o limite de 15 minutos.");

            return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _original?.Dispose();
        DeleteTemporary(_temporary);
    }

    private static void DeleteTemporary(string? path)
    {
        if (path is null)
            return;

        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
