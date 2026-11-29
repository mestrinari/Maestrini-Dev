using System.Net;
using System.Text.Json;
using MaestriniDev.Services.PetAi;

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
