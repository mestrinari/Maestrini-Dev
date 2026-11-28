using MaestriniDev.Services;

var root = Directory.CreateTempSubdirectory("maestrini-clipboard-");
try
{
    LegacyCollectionsRoundTrip();
    InvalidFileRemainsUntouched();
    InterruptedReplacementKeepsPreviousContents();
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

static ClipboardJsonFile<List<ClipboardCacheItem>> CreateCacheFile(string path) =>
    new(path, "histórico", ClipboardJsonStorage.ValidItems);

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
