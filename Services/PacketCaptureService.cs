using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;

namespace MaestriniDev.Services;

public sealed class PacketCaptureService
{
    private readonly Func<string[], CancellationToken, Task> _run;
    private readonly Func<bool> _isAdministrator;
    private readonly string _captureLockPath;
    private FileStream? _captureLease;
    private readonly SemaphoreSlim _operation = new(1, 1);
    public string? FilePath { get; private set; }
    public bool Running { get; private set; }
    public bool ConversionPending => !Running && FilePath != null;

    public PacketCaptureService() : this(RunAsync, IsAdministrator,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaestriniDev", "pktmon-capture")) { }

    internal PacketCaptureService(Func<string[], CancellationToken, Task> run, Func<bool> isAdministrator, string captureLockPath)
    {
        _run = run;
        _isAdministrator = isAdministrator;
        _captureLockPath = captureLockPath;
    }

    private static bool IsAdministrator()
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public async Task StartAsync(string path)
    {
        if (!await _operation.WaitAsync(0))
            throw new InvalidOperationException("Já existe uma operação de captura de pacotes em andamento.");
        try
        {
            if (!_isAdministrator())
                throw new InvalidOperationException("Para capturar pacotes, abra o Maestrini Dev como administrador. Conexões e proxy não exigem essa etapa.");
            if (FilePath != null)
                throw new InvalidOperationException("Encerre e salve a captura anterior antes de iniciar outra.");
            path = Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(path), ".etl", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Escolha um destino com extensão ETL.");

            var lease = RecoveryJournalFile.AcquireLock(_captureLockPath,
                "Outra instância do Maestrini Dev está usando a captura de pacotes.");
            try
            {
                if (File.Exists(path) || Directory.Exists(path))
                    throw new IOException("O destino ETL já existe. Escolha um novo arquivo para a captura.");
                await _run(["start", "--capture", "--pkt-size", "0", "--file-size", "128", "--log-mode", "circular", "--file-name", path], CancellationToken.None);
                _captureLease = lease;
                FilePath = path;
                Running = true;
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }
        finally { _operation.Release(); }
    }

    public Task<string> StopAsync() => StopAsync(CancellationToken.None);

    public async Task<string> StopAsync(CancellationToken conversionCancellation)
    {
        if (!await _operation.WaitAsync(0))
            throw new InvalidOperationException("Já existe uma operação de captura de pacotes em andamento.");
        try
        {
            var path = FilePath ?? throw new InvalidOperationException("Não há captura de pacotes iniciada por esta janela.");
            if (Running)
            {
                await _run(["stop"], CancellationToken.None);
                Running = false;
                _captureLease?.Dispose();
                _captureLease = null;
            }

            return await ConvertPendingAsync(path, conversionCancellation);
        }
        finally { _operation.Release(); }
    }

    public async Task<string> ConvertExistingAsync(string path, CancellationToken cancellation)
    {
        if (!await _operation.WaitAsync(0))
            throw new InvalidOperationException("Já existe uma operação de captura de pacotes em andamento.");
        try
        {
            if (FilePath != null)
                throw new InvalidOperationException("Encerre e salve a captura anterior antes de abrir outro ETL.");
            path = Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(path), ".etl", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new IOException("Selecione um arquivo ETL existente.");
            cancellation.ThrowIfCancellationRequested();
            FilePath = path;
            return await ConvertPendingAsync(path, cancellation);
        }
        finally { _operation.Release(); }
    }

    public string DeferConversion()
    {
        if (!_operation.Wait(0))
            throw new InvalidOperationException("Já existe uma operação de captura de pacotes em andamento.");
        try
        {
            if (!ConversionPending)
                throw new InvalidOperationException("Não há conversão pendente.");
            var path = FilePath!;
            FilePath = null;
            return path;
        }
        finally { _operation.Release(); }
    }

    private async Task<string> ConvertPendingAsync(string path, CancellationToken conversionCancellation)
    {
        conversionCancellation.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(path)!;
        var destination = Path.ChangeExtension(path, ".pcapng");
        if (File.Exists(destination))
            destination = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(path)}-{Guid.NewGuid():N}.pcapng");

        var temporary = Path.Combine(directory, $".pktmon-{Guid.NewGuid():N}.pcapng");
        try
        {
            await _run(["etl2pcap", path, "--out", temporary], conversionCancellation);
            conversionCancellation.ThrowIfCancellationRequested();
            if (!File.Exists(temporary) || new FileInfo(temporary).Length == 0)
                throw new IOException("O Pktmon não gerou um arquivo PCAPNG.");
            await Task.Run(() => ValidatePcapng(temporary, conversionCancellation), conversionCancellation);
            conversionCancellation.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            FilePath = null;
            return destination;
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static void ValidatePcapng(string path, CancellationToken cancellation)
    {
        using var file = File.OpenRead(path);
        var length = file.Length;
        Span<byte> header = stackalloc byte[8];
        Span<byte> word = stackalloc byte[4];
        var hasSection = false;
        var littleEndian = false;
        while (file.Position < length)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = file.Position;
            if (length - start < 12) throw InvalidPcapng();
            file.ReadExactly(header);
            var isSection = BinaryPrimitives.ReadUInt32LittleEndian(header) == 0x0A0D0D0A;
            if (isSection)
            {
                file.ReadExactly(word);
                var byteOrder = BinaryPrimitives.ReadUInt32LittleEndian(word);
                if (byteOrder is not (0x1A2B3C4D or 0x4D3C2B1A)) throw InvalidPcapng();
                littleEndian = byteOrder == 0x1A2B3C4D;
                hasSection = true;
            }

            var blockLength = ReadPcapngWord(header[4..], littleEndian);
            if (!hasSection || blockLength < (isSection ? 28 : 12) || blockLength % 4 != 0
                || blockLength > length - start)
                throw InvalidPcapng();

            file.Position = start + blockLength - word.Length;
            file.ReadExactly(word);
            if (ReadPcapngWord(word, littleEndian) != blockLength) throw InvalidPcapng();
        }
        if (!hasSection) throw InvalidPcapng();
    }

    private static uint ReadPcapngWord(ReadOnlySpan<byte> word, bool littleEndian) => littleEndian
        ? BinaryPrimitives.ReadUInt32LittleEndian(word)
        : BinaryPrimitives.ReadUInt32BigEndian(word);

    private static InvalidDataException InvalidPcapng() =>
        new("O Pktmon gerou um PCAPNG inválido ou incompleto.");

    private static async Task RunAsync(string[] args, CancellationToken cancellation)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pktmon.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var timeout = args[0] == "etl2pcap" ? TimeSpan.FromMinutes(2) : Timeout.InfiniteTimeSpan;
        var result = await RunDiagnosticProcessAsync(info, timeout, cancellation);
        if (result.ExitCode != 0)
            throw new IOException($"Pktmon ({result.ExitCode}): {result.Output} {result.Error}");
    }

    internal static async Task<(int ExitCode, string Output, string Error)> RunDiagnosticProcessAsync(
        ProcessStartInfo info, TimeSpan timeout, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(timeout);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellation);
        var token = stopping.Token;
        using var process = Process.Start(info) ?? throw new IOException("Não foi possível iniciar o Pktmon.");
        var output = ReadDiagnosticAsync(process.StandardOutput, token);
        var error = ReadDiagnosticAsync(process.StandardError, token);
        var completed = Task.WhenAll(process.WaitForExitAsync(token), output, error);
        try
        {
            await completed.WaitAsync(token);
            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Only the converter process started by this call is eligible for termination.
            try
            {
                if (!process.HasExited) process.Kill();
            }
            catch (InvalidOperationException) when (process.HasExited) { }
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.ThrowIfCancellationRequested();
            throw new TimeoutException("A conversão para PCAPNG excedeu o tempo limite.");
        }
    }

    internal static async Task<string> ReadDiagnosticAsync(TextReader reader, CancellationToken cancellation = default)
    {
        const int limit = 4096;
        var text = new StringBuilder(limit);
        var buffer = new char[1024];
        var clipped = false;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellation)) > 0)
        {
            var keep = Math.Min(read, limit - text.Length);
            text.Append(buffer, 0, keep);
            clipped |= keep < read;
        }
        if (clipped) text.Append("\n[… saída limitada]");
        return text.ToString();
    }
}
