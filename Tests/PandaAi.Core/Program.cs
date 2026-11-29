using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using MaestriniDev.Services.PetAi;

if (args is ["--child", var mode])
{
    using var input = Console.OpenStandardInput();
    using var output = Console.OpenStandardOutput();
    using var errors = Console.OpenStandardError();
    switch (mode)
    {
        case "echo":
            await errors.WriteAsync(new byte[32 * 1024]);
            await input.CopyToAsync(output);
            return;
        case "overflow":
            await output.WriteAsync(new byte[8192]);
            break;
        case "error-overflow":
            await errors.WriteAsync(new byte[70 * 1024]);
            break;
        case "cancel":
            await output.WriteAsync(new byte[] { 1 });
            break;
    }

    await Task.Delay(Timeout.InfiniteTimeSpan);
    return;
}

var valid = JsonSerializer.Serialize(new
{
    message = new { content = """{"action":"chat","reply":"Resposta sintética","title":"","steps":[]}""" }
});
using (var client = new HttpClient(new FakeHandler(request =>
{
    Check(request.Method == HttpMethod.Post && request.RequestUri?.AbsoluteUri == "http://127.0.0.1:11434/api/chat",
        "a consulta usa o endereço local do Ollama");
    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(valid) };
})))
{
    var reply = await PetChatService.AskAsync(client, "Texto sintético", TimeSpan.FromSeconds(5), default);
    Check(reply.Action == "chat" && reply.Reply == "Resposta sintética", "uma resposta válida chega ao Panda");
}

await Expect<InvalidDataException>(new ByteArrayContent(new byte[PetChatService.MaximumResponseBytes + 1]),
    "256 KiB", "a resposta acima do limite é recusada ao ler o cabeçalho");
await Expect<InvalidDataException>(new UndeclaredContent(new byte[PetChatService.MaximumResponseBytes + 1]),
    "256 KiB", "a resposta sem tamanho declarado também é limitada durante a leitura");
await Expect<InvalidDataException>(new StringContent("""{"message": {}}"""),
    "sem conteúdo", "um envelope sem conteúdo tem diagnóstico próprio");
await Expect<InvalidDataException>(new StringContent("""{"message":{"content":"{"}}"""),
    "JSON inválido", "uma resposta com JSON interno inválido tem diagnóstico próprio");

await Expect<InvalidOperationException>(new StringContent("ignorado"),
    "HTTP 503", "um erro HTTP tem diagnóstico próprio", HttpStatusCode.ServiceUnavailable);

using (var client = new HttpClient(new FakeHandler(_ => throw new HttpRequestException("falha sintética"))))
{
    await CheckFailure<InvalidOperationException>(() => PetChatService.AskAsync(client, "Teste", TimeSpan.FromSeconds(5), default),
        "está em execução", "a indisponibilidade do Ollama tem diagnóstico próprio");
}

using (var blocked = new BlockingStream())
using (var client = Respond(new StreamContent(blocked)))
using (var cancellation = new CancellationTokenSource())
{
    var request = PetChatService.AskAsync(client, "Teste", TimeSpan.FromSeconds(5), cancellation.Token);
    await blocked.Reading.WaitAsync(TimeSpan.FromSeconds(3));
    cancellation.Cancel();
    await CheckFailure<OperationCanceledException>(() => request, "", "o cancelamento interrompe a leitura do corpo");
}

using (var blocked = new BlockingStream())
using (var client = Respond(new StreamContent(blocked)))
{
    await CheckFailure<TimeoutException>(() => PetChatService.AskAsync(client, "Teste", TimeSpan.FromMilliseconds(200), default),
        "tempo limite", "o prazo da consulta também cobre a leitura do corpo");
}

using (var input = new MemoryStream(Encoding.UTF8.GetBytes("áudio sintético")))
using (var output = new MemoryStream())
{
    await RunChild("echo", input, output, 1024, TimeSpan.FromSeconds(5));
    Check(Encoding.UTF8.GetString(output.ToArray()) == "áudio sintético",
        "o processo recebe a entrada e drena a saída e os diagnósticos");
}
foreach (var channel in new[] { "overflow", "error-overflow" })
{
    using var output = new MemoryStream();
    await CheckFailure<InvalidDataException>(
        () => RunChild(channel, Stream.Null, output, 1024, TimeSpan.FromSeconds(5)),
        "limite de saída", $"o processo é interrompido ao atingir o limite de {channel}");
}
await CheckFailure<TimeoutException>(() => RunChild("wait", Stream.Null, Stream.Null, 1024, TimeSpan.FromMilliseconds(250)),
    "tempo limite", "o tempo limite interrompe um processo local ocupado");

using (var output = new SignallingOutput())
using (var cancellation = new CancellationTokenSource())
{
    var pending = RunChild("cancel", Stream.Null, output, 1024, TimeSpan.FromSeconds(10), cancellation.Token);
    await output.Received.WaitAsync(TimeSpan.FromSeconds(5));
    cancellation.Cancel();
    await CheckFailure<OperationCanceledException>(() => pending, "", "o cancelamento interrompe um processo local em execução");
}

static Task RunChild(string mode, Stream input, Stream output, int limit, TimeSpan timeout, CancellationToken token = default)
{
    var executable = Environment.ProcessPath!;
    var start = new ProcessStartInfo(executable)
    {
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        CreateNoWindow = true
    };
    if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--child");
    start.ArgumentList.Add(mode);
    return PetProcessRunner.RunAsync(start, input, output, limit, "Provedor sintético", timeout, token);
}

static HttpClient Respond(HttpContent content, HttpStatusCode status = HttpStatusCode.OK) =>
    new(new FakeHandler(_ => new HttpResponseMessage(status) { Content = content }));

static async Task Expect<T>(HttpContent content, string message, string description, HttpStatusCode status = HttpStatusCode.OK)
    where T : Exception
{
    using var client = Respond(content, status);
    await CheckFailure<T>(() => PetChatService.AskAsync(client, "Teste", TimeSpan.FromSeconds(5), default), message, description);
}

static async Task CheckFailure<T>(Func<Task> request, string message, string description) where T : Exception
{
    try { await request(); }
    catch (T error)
    {
        Check(error.Message.Contains(message, StringComparison.Ordinal), description);
        return;
    }
    Check(false, description);
}

static void Check(bool condition, string description)
{
    if (!condition)
        throw new InvalidOperationException($"FAIL: {description}");
    Console.WriteLine($"PASS: {description}");
}

sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}

sealed class UndeclaredContent(byte[] bytes) : ByteArrayContent(bytes)
{
    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

sealed class BlockingStream : Stream
{
    private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Reading => _reading.Task;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _reading.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return 0;
    }
}

sealed class SignallingOutput : MemoryStream
{
    private readonly TaskCompletionSource _received = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Received => _received.Task;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var write = base.WriteAsync(buffer, cancellationToken);
        _received.TrySetResult();
        return write;
    }
}
