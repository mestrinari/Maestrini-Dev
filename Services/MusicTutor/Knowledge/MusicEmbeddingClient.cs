using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Services.MusicTutor.Knowledge;

internal sealed record OllamaInstalledModels(string[] ChatModels, string[] EmbeddingModels, string[] AllModels);

internal static class MusicEmbeddingClient
{
    private const int MaximumResponseBytes = 8 * 1024 * 1024;
    internal const int DefaultEmbeddingBatchSize = 24;

    private static HttpClient Client => OllamaClient.Shared;

    internal static async Task<OllamaInstalledModels> ListInstalledModelsAsync(CancellationToken token = default)
    {
        var cfg = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        await OllamaRuntimeService.EnsureRunningAsync(cfg.Endpoint.Port, token).ConfigureAwait(false);
        return await ListInstalledModelsAsync(Client, cfg, token).ConfigureAwait(false);
    }

    internal static async Task<OllamaInstalledModels> ListInstalledModelsAsync(
        HttpClient client,
        PetChatConfiguration configuration,
        CancellationToken token = default)
    {
        var tagsUri = new UriBuilder("http", "127.0.0.1", configuration.Port, "/api/tags").Uri;
        using var request = new HttpRequestMessage(HttpMethod.Get, tagsUri);
        try
        {
            using var doc = await PetOperationDeadline.RunAsync(
                async ct => await SendAndReadJsonAsync(client, request, model: null, ct).ConfigureAwait(false),
                TimeSpan.FromSeconds(15),
                "A listagem de modelos locais no Ollama excedeu o tempo limite.",
                token).ConfigureAwait(false);

            var all = new List<string>();
            if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in models.EnumerateArray())
                    if (item.TryGetProperty("name", out var nameEl) && nameEl.GetString() is { Length: > 0 } name)
                        all.Add(name);
            }

            var embed = all.Where(IsEmbeddingModelName).Distinct(StringComparer.Ordinal).ToArray();
            var chat = all.Where(n => !IsEmbeddingModelName(n)).Distinct(StringComparer.Ordinal).ToArray();
            if (chat.Length == 0 && all.Count > 0)
                chat = [.. all];
            return new OllamaInstalledModels(chat, embed, [.. all]);
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException($"Ollama inacessível em 127.0.0.1:{configuration.Port}.", ex);
        }
    }

    internal static bool IsEmbeddingModelName(string name) => InferenceModelRegistry.IsEmbeddingTag(name);

    internal static bool SameEmbeddingModel(string? left, string? right) =>
        !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
        && string.Equals(WithDefaultTag(left), WithDefaultTag(right), StringComparison.OrdinalIgnoreCase);

    private static string WithDefaultTag(string model)
    {
        model = model.Trim();
        return model.LastIndexOf(':') > model.LastIndexOf('/') ? model : model + ":latest";
    }

    internal static async Task<float[][]> EmbedBatchAsync(
        IReadOnlyList<string> inputs,
        string model,
        CancellationToken token = default)
    {
        var cfg = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        await OllamaRuntimeService.EnsureRunningAsync(cfg.Endpoint.Port, token).ConfigureAwait(false);
        return await EmbedBatchAsync(Client, inputs, model, cfg, token).ConfigureAwait(false);
    }

    internal static async Task<float[][]> EmbedBatchAsync(
        HttpClient client,
        IReadOnlyList<string> inputs,
        string model,
        PetChatConfiguration configuration,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count == 0)
            return [];
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Informe o nome do modelo de embedding no Ollama (ex.: nomic-embed-text).");

        var uri = new UriBuilder("http", "127.0.0.1", configuration.Port, "/api/embed").Uri;
        using var request = OllamaClient.Post(uri, model.Trim(), new { model = model.Trim(), input = inputs, keep_alive = "2m" });

        try
        {
            return await OllamaClient.RunAsync(client, request, "embedding", async ct =>
            {
                using var doc = await SendAndReadJsonAsync(client, request, model.Trim(), ct).ConfigureAwait(false);
                if (!doc.RootElement.TryGetProperty("embeddings", out var embeddingsEl)
                    || embeddingsEl.ValueKind != JsonValueKind.Array
                    || embeddingsEl.GetArrayLength() != inputs.Count)
                    throw new InvalidDataException("O Ollama retornou formato de embeddings inesperado.");

                var result = new float[inputs.Count][];
                var idx = 0;
                foreach (var row in embeddingsEl.EnumerateArray())
                {
                    if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() == 0)
                        throw new InvalidDataException("O Ollama retornou um vetor de embedding vazio.");
                    var vector = new float[row.GetArrayLength()];
                    var col = 0;
                    foreach (var val in row.EnumerateArray())
                        vector[col++] = (float)val.GetDouble();
                    result[idx++] = NormalizeL2(vector);
                }
                return result;
            }, configuration.Timeout, "A geração de embeddings no Ollama excedeu o tempo limite.", token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
        {
            throw new InvalidOperationException(
                $"A conexão com o Ollama foi recusada em 127.0.0.1:{configuration.Port}.", ex);
        }
    }

    internal static async Task<KnowledgeSongEntry> IndexSongEmbeddingsAsync(
        MusicKnowledgeStore store,
        string songId,
        string embeddingModel,
        HttpClient? httpClient = null,
        PetChatConfiguration? configuration = null,
        CancellationToken token = default,
        int batchSize = DefaultEmbeddingBatchSize)
    {
        var chunks = store.LoadChunks(songId);
        if (chunks.Count == 0)
        {
            var reindexed = store.ReindexSong(songId);
            chunks = store.LoadChunks(songId);
            if (chunks.Count == 0)
                return reindexed;
        }

        using var pipeline = InferenceRun.BeginPipeline();
        var cfg = configuration ?? PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
        if (httpClient is null)
            await OllamaRuntimeService.EnsureRunningAsync(cfg.Endpoint.Port, token).ConfigureAwait(false);
        var effectiveBatchSize = Math.Max(1, batchSize);
        var items = new List<SongChunkVector>(chunks.Count);
        var dims = 0;
        for (var offset = 0; offset < chunks.Count; offset += effectiveBatchSize)
        {
            token.ThrowIfCancellationRequested();
            var slice = chunks.Skip(offset).Take(effectiveBatchSize).ToArray();
            var texts = slice.Select(c => c.Text).ToArray();
            var vectors = httpClient is null
                ? await EmbedBatchAsync(Client, texts, embeddingModel, cfg, token).ConfigureAwait(false)
                : await EmbedBatchAsync(httpClient, texts, embeddingModel, cfg, token).ConfigureAwait(false);

            for (var i = 0; i < slice.Length; i++)
            {
                if (dims == 0)
                    dims = vectors[i].Length;
                else if (vectors[i].Length != dims)
                    throw new InvalidDataException("O Ollama retornou vetores com dimensionalidade inconsistente entre lotes.");
                items.Add(new SongChunkVector(slice[i].ChunkId, vectors[i]));
            }
        }

        return store.SaveEmbeddings(songId, embeddingModel.Trim(), dims, items);
    }

    internal static float[] NormalizeL2(float[] vector)
    {
        double sumSq = 0;
        for (var i = 0; i < vector.Length; i++)
            sumSq += (double)vector[i] * vector[i];
        if (sumSq <= 1e-12)
            return vector;
        var norm = (float)(1.0 / Math.Sqrt(sumSq));
        var normalized = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++)
            normalized[i] = vector[i] * norm;
        return normalized;
    }

    internal static double CosineSimilarityNormalized(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
            return 0;
        double dot = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (float.IsFinite(a[i]) && float.IsFinite(b[i]))
                dot += (double)a[i] * b[i];
        }
        return double.IsFinite(dot) ? dot : 0;
    }

    private static async Task<JsonDocument> SendAndReadJsonAsync(
        HttpClient client,
        HttpRequestMessage request,
        string? model,
        CancellationToken token)
    {
        try
        {
            using var response = await OllamaClient.SendAsync(client, request, token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NotFound && !string.IsNullOrWhiteSpace(model))
                    throw new InvalidOperationException(
                        $"Modelo '{model}' não encontrado no Ollama. Execute 'ollama pull {model}' no terminal.");
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                    throw new InvalidOperationException("O Ollama está ocupado ou iniciando o modelo (HTTP 503). Tente novamente em instantes.");
                throw new InvalidOperationException($"O Ollama respondeu com HTTP {(int)response.StatusCode}.");
            }

            return await OllamaClient.ReadJsonAsync(response.Content, MaximumResponseBytes,
                "A resposta de embedding do Ollama excedeu 8 MiB.", token).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("O Ollama retornou JSON inválido na resposta de embedding.", ex);
        }
    }
}

