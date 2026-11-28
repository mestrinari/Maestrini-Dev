using MaestriniDev.Services;

var root = Directory.CreateTempSubdirectory("maestrini-clipboard-");
try
{
    LegacyCollectionsRoundTrip();
    InvalidFileRemainsUntouched();
    InterruptedReplacementKeepsPreviousContents();
    HistoryWriterCombinesPendingWritesAndSavesOnClose();
    HistoryWriterRetriesLatestSnapshotOnClose();
}
finally
{
    root.Delete(recursive: true);
}

void LegacyCollectionsRoundTrip()
{
    var path = Path.Combine(root.FullName, "saves.json");
    File.WriteAllText(path, """
        [{"Id":"save","Nome":"Conjunto","Descricao":"Descrição",
          "Itens":[{"Id":"item","Texto":"conteúdo sintético","Fixado":true,"Ordem":0,"PreviewTexto":"visualização"}],
          "ResumoItens":"resumo"}]
        """);
    var file = new ClipboardJsonFile<List<ClipboardSavePack>>(path, "conjuntos", saves =>
        saves.All(ClipboardJsonStorage.ValidPack));
    var loaded = file.Load();
    Check(loaded is { Count: 1 } && loaded[0].Itens[0].Fixado, "O JSON anterior deve ser carregado com seus itens fixados.");
    loaded![0].Nome = "Renomeado";
    Check(file.Save(loaded) && file.Load()?[0].Nome == "Renomeado", "O conjunto renomeado deve permanecer legível.");
    Console.WriteLine("PASS: arquivos existentes continuam legíveis e graváveis.");
}

void InvalidFileRemainsUntouched()
{
    foreach (var invalid in new[] { "[", "null", "[null]", """[{"Texto":null}]""" })
    {
        var path = Path.Combine(root.FullName, "invalido.json");
        File.WriteAllText(path, invalid);
        var file = CreateCacheFile(path);
        Check(file.Load() == null && file.Warning != null, "Uma estrutura inválida deve produzir um aviso.");
        Check(!file.Save([new() { Texto = "novo" }]) && File.ReadAllText(path) == invalid,
            "Uma tentativa de salvar não deve substituir o arquivo inválido.");
    }

    var independent = CreateCacheFile(Path.Combine(root.FullName, "independente.json"));
    Check(independent.Load() == null && independent.Warning == null &&
        independent.Save([new() { Texto = "outro arquivo" }]),
        "Uma coleção inválida não deve impedir o armazenamento de outra.");
    Console.WriteLine("PASS: arquivos ilegíveis são preservados e o outro armazenamento continua disponível.");
}

void InterruptedReplacementKeepsPreviousContents()
{
    var path = Path.Combine(root.FullName, "historico.json");
    var file = CreateCacheFile(path);
    Check(file.Load() == null && file.Save([new() { Texto = "anterior" }]), "O primeiro histórico deve ser gravado.");
    var original = File.ReadAllBytes(path);

    file.BeforeReplace = () => throw new IOException("Interrupção sintética");
    Check(!file.Save([new() { Texto = "novo" }]) && file.Warning != null &&
        File.ReadAllBytes(path).SequenceEqual(original), "O arquivo anterior deve ficar intacto após falha.");
    Check(!Directory.EnumerateFiles(root.FullName, ".clipboard-*.tmp").Any(), "O temporário deve ser removido.");

    file.BeforeReplace = null;
    Check(file.Save([new() { Texto = "novo" }]) && file.Warning == null && file.Load()?[0].Texto == "novo",
        "Uma nova gravação válida deve remover o aviso.");
    Console.WriteLine("PASS: falha de substituição preserva o arquivo anterior e permite nova tentativa.");
}

void HistoryWriterCombinesPendingWritesAndSavesOnClose()
{
    var path = Path.Combine(root.FullName, "historico-fila.json");
    var file = CreateCacheFile(path);
    using var writingStarted = new ManualResetEventSlim();
    using var allowFirstWrite = new ManualResetEventSlim();
    var writes = 0;
    file.BeforeReplace = () =>
    {
        if (Interlocked.Increment(ref writes) == 1)
        {
            writingStarted.Set();
            if (!allowFirstWrite.Wait(TimeSpan.FromSeconds(10)))
                throw new IOException("Tempo limite da gravação sintética.");
        }
    };
    var writer = new ClipboardHistoryWriter(file, () => { });
    try
    {
        writer.Schedule([new() { Texto = "primeiro" }]);
        Check(writingStarted.Wait(TimeSpan.FromSeconds(10)), "A gravação deve iniciar em segundo plano.");
        writer.Schedule([new() { Texto = "intermediário" }]);
        writer.Schedule([new() { Texto = "último" }]);
        Check(writes == 1 && !File.Exists(path), "As novas alterações devem entrar na fila sem esperar pelo disco.");
    }
    finally
    {
        allowFirstWrite.Set();
        writer.Complete();
    }

    Check(writes == 2 && file.Load()?[0].Texto == "último",
        "O encerramento deve gravar a versão mais recente e descartar a versão intermediária.");
    Console.WriteLine("PASS: gravação em segundo plano agrupa alterações e persiste a última versão no encerramento.");
}

void HistoryWriterRetriesLatestSnapshotOnClose()
{
    var path = Path.Combine(root.FullName, "historico-retry.json");
    var file = CreateCacheFile(path);
    var warnings = new List<string?>();
    var attempts = 0;
    file.BeforeReplace = () =>
    {
        if (++attempts == 1)
            throw new IOException("Falha temporária sintética.");
    };

    var writer = new ClipboardHistoryWriter(file, () => warnings.Add(file.Warning));
    writer.Schedule([new() { Texto = "último" }]);
    writer.Complete();

    Check(attempts == 2 && warnings.Count == 2 && warnings[0] != null && warnings[1] == null,
        "O encerramento deve repetir a gravação uma vez e informar a falha e a recuperação.");
    Check(file.Load()?[0].Texto == "último", "A nova tentativa deve persistir a versão mais recente.");
    Console.WriteLine("PASS: nova tentativa no encerramento recupera falha temporária e limpa o aviso.");
}

static ClipboardJsonFile<List<ClipboardCacheItem>> CreateCacheFile(string path) =>
    new(path, "histórico", ClipboardJsonStorage.ValidItems);

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
