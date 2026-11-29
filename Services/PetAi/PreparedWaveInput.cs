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

    public static FileStream OpenForTranscription(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = File.OpenRead(path);
        try
        {
            using var reader = OpenReader(input);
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
            using var writer = new WaveFileWriter(temporary, WhisperFormat);
            var buffer = new byte[32768];
            long available = (long)(WhisperFormat.AverageBytesPerSecond * MaximumDuration.TotalSeconds);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = resampler.Read(buffer, 0, buffer.Length);
                if (read == 0)
                    break;
                cancellationToken.ThrowIfCancellationRequested();
                if (read > available)
                    throw new InvalidDataException("O áudio convertido excede o limite de 15 minutos.");

                writer.Write(buffer, 0, read);
                available -= read;
            }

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

        var reader = new WaveFileReader(input);
        try
        {
            var format = reader.WaveFormat;
            if (reader.Length <= 0 || reader.Length > input.Length - input.Position ||
                format.AverageBytesPerSecond <= 0 || format.BlockAlign <= 0 ||
                format.SampleRate <= 0 || format.Channels <= 0)
                throw new InvalidDataException("O WAV está vazio ou incompleto.");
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
