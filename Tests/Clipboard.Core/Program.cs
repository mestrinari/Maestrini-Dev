using MaestriniDev.Services;

var root = Directory.CreateTempSubdirectory("maestrini-clipboard-");
try
{
    LegacyCollectionsRoundTrip();
    InvalidFileRemainsUntouched();
    InterruptedReplacementKeepsPreviousContents();
    HistoryWriterCombinesPendingWritesAndSavesOnClose();
    HistoryWriterRetriesLatestSnapshotOnClose();
    ClipboardFilesRejectOversizedReads();
    ClipboardFilesKeepPreviousVersionWhenWriteExceedsLimit();
    ConfirmedWritesReportFailuresAndAllowRetry();
    CanceledReplacementPreservesDestination();
    CapturePreferenceSurvivesRestart();
    CapturePreferenceHandlesReadAndWriteFailures();
    CapturePreferenceRequiresExplicitResumeAfterReload();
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

void ClipboardFilesRejectOversizedReads()
{
    const int limit = 512;
    var path = Path.Combine(root.FullName, "historico-limite.json");
    var file = CreateCacheFile(path, limit);
    var atLimit = "[]".PadRight(limit);
    File.WriteAllText(path, atLimit);
    Check(file.Load() is { Count: 0 }, "Um arquivo válido com o tamanho exato do limite deve ser aceito.");

    var tooLarge = atLimit + " ";
    File.WriteAllText(path, tooLarge);
    Check(file.Load() == null && file.Warning?.Contains("limite de tamanho") == true,
        "Um arquivo acima do limite deve ter um diagnóstico de tamanho.");
    Check(!file.Save([]) && File.ReadAllText(path) == tooLarge,
        "Leitura acima do limite deve proteger o arquivo original contra novas gravações.");

    var importPath = Path.Combine(root.FullName, "importar-limite.json");
    File.WriteAllText(importPath, """{"Nome":"Teste","Itens":[]}""".PadRight(limit + 1));
    try
    {
        ClipboardJsonStorage.Read<ClipboardSavePack>(importPath, limit);
        throw new InvalidOperationException("Um conjunto acima do limite não deve ser importado.");
    }
    catch (ClipboardFileTooLargeException)
    {
        Console.WriteLine("PASS: leitura e importação aplicam o limite de tamanho e preservam o original.");
    }
}

void ClipboardFilesKeepPreviousVersionWhenWriteExceedsLimit()
{
    const int limit = 512;
    var path = Path.Combine(root.FullName, "historico-gravacao-limite.json");
    var file = CreateCacheFile(path, limit);
    Check(file.Save([new() { Texto = "anterior" }]), "O histórico pequeno deve ser gravado.");
    var original = File.ReadAllBytes(path);

    Check(!file.Save([new() { Texto = new string('a', limit) }]) &&
          file.Warning?.Contains("limite de tamanho") == true &&
          File.ReadAllBytes(path).SequenceEqual(original),
        "Uma gravação acima do limite deve preservar a versão anterior.");
    Check(!Directory.EnumerateFiles(root.FullName, ".clipboard-*.tmp").Any(),
        "A gravação recusada deve limpar o arquivo temporário.");
    Check(file.Save([new() { Texto = "recuperado" }]) && file.Warning == null && file.Load()?[0].Texto == "recuperado",
        "Uma versão menor deve voltar a ser gravada normalmente.");
    Console.WriteLine("PASS: gravação acima do limite preserva a versão anterior e permite recuperação.");
}

void ConfirmedWritesReportFailuresAndAllowRetry()
{
    var path = Path.Combine(root.FullName, "gravacao-confirmada.json");
    var file = CreateCacheFile(path);
    file.SaveConfirmed([new() { Texto = "versão anterior" }]);
    var previous = File.ReadAllBytes(path);

    file.BeforeReplace = () => throw new IOException("Falha sintética.");
    try
    {
        file.SaveConfirmed([new() { Texto = "nova versão" }]);
        throw new InvalidOperationException("Uma gravação rejeitada deve lançar uma exceção.");
    }
    catch (IOException error)
    {
        Check(error.Message.Contains("arquivo anterior foi preservado") && File.ReadAllBytes(path).SequenceEqual(previous),
            "A mensagem deve confirmar que o arquivo anterior foi preservado.");
    }

    file.BeforeReplace = null;
    file.SaveConfirmed([new() { Texto = "nova versão" }]);
    Check(file.Load()?[0].Texto == "nova versão", "Uma nova tentativa deve confirmar a gravação.");
    Console.WriteLine("PASS: gravações confirmadas sinalizam falhas e permitem uma nova tentativa.");
}

void CanceledReplacementPreservesDestination()
{
    var path = Path.Combine(root.FullName, "exportacao-cancelada.json");
    ClipboardJsonStorage.Write(path, new ClipboardSavePack { Nome = "versão anterior" });
    var previous = File.ReadAllBytes(path);
    using var cancellation = new CancellationTokenSource();

    try
    {
        ClipboardJsonStorage.Write(path, new ClipboardSavePack { Nome = "nova versão" }, () =>
        {
            cancellation.Cancel();
            cancellation.Token.ThrowIfCancellationRequested();
        });
        throw new InvalidOperationException("A substituição deveria ter sido cancelada.");
    }
    catch (OperationCanceledException error) when (error.CancellationToken == cancellation.Token)
    {
        Check(File.ReadAllBytes(path).SequenceEqual(previous) &&
              !Directory.EnumerateFiles(root.FullName, ".clipboard-*.tmp").Any(),
            "O cancelamento antes da substituição deve preservar o destino e limpar o temporário.");
    }

    Console.WriteLine("PASS: exportação cancelada antes da substituição preserva o destino.");
}

void CapturePreferenceSurvivesRestart()
{
    var path = Path.Combine(root.FullName, "captura-preferencia.json");
    var preference = new ClipboardCapturePreference(path);
    Check(!preference.IsPaused && preference.Warning == null, "Um arquivo ausente deve conservar o padrão inicial.");

    preference.SetPaused(true);
    var reopened = new ClipboardCapturePreference(path);
    Check(reopened.IsPaused && reopened.Warning == null, "A pausa deve continuar após reabrir.");

    reopened.SetPaused(false);
    Check(!new ClipboardCapturePreference(path).IsPaused, "A retomada explícita deve permanecer após reabrir.");
    Console.WriteLine("PASS: pausa e retomada do Clipboard sobrevivem ao reinício.");
}

void CapturePreferenceHandlesReadAndWriteFailures()
{
    var invalidPath = Path.Combine(root.FullName, "captura-preferencia-ilegivel.json");
    File.WriteAllText(invalidPath, "null");
    var invalid = new ClipboardCapturePreference(invalidPath);
    Check(invalid.IsPaused && invalid.Warning != null, "Uma preferência inválida deve manter a captura pausada.");
    invalid.SetPaused(false);
    Check(!new ClipboardCapturePreference(invalidPath).IsPaused && invalid.Warning == null,
        "A retomada explícita deve recuperar uma preferência inválida.");

    var blockedPath = Path.Combine(root.FullName, "captura-preferencia-bloqueada.json");
    var preference = new ClipboardCapturePreference(blockedPath);
    Directory.CreateDirectory(blockedPath);
    preference.SetPaused(true);
    Check(preference.IsPaused && preference.PausePending && preference.Warning != null,
        "A pausa deve ser aplicada na sessão mesmo quando o arquivo não pode ser gravado.");
    preference.SetPaused(false);
    Check(preference.IsPaused && preference.Warning != null,
        "Uma falha de gravação ao retomar deve manter a captura pausada.");

    Directory.Delete(blockedPath);
    preference.SetPaused(true);
    Check(preference.IsPaused && !preference.PausePending && preference.Warning == null &&
          new ClipboardCapturePreference(blockedPath).IsPaused,
        "Uma nova tentativa após resolver o bloqueio deve gravar a pausa.");
    Console.WriteLine("PASS: falhas de leitura e escrita mantêm a captura pausada e permitem recuperação.");
}

void CapturePreferenceRequiresExplicitResumeAfterReload()
{
    var path = Path.Combine(root.FullName, "recarga-captura-preferencia.json");
    var preference = new ClipboardCapturePreference(path);
    preference.SetPaused(false);
    var previous = File.ReadAllBytes(path);
    var invalid = "{"u8.ToArray();
    File.WriteAllBytes(path, invalid);
    preference.Reload();
    Check(preference.IsPaused && preference.Warning is not null && File.ReadAllBytes(path).SequenceEqual(invalid),
        "Uma preferência corrompida durante a recarga deve pausar a captura e preservar o arquivo.");

    File.WriteAllBytes(path, previous);
    preference.Reload();
    Check(preference.IsPaused && new ClipboardCapturePreference(path).IsPaused,
        "Recuperar o acesso ao arquivo anterior não retoma a captura na sessão nem no reinício.");
    preference.SetPaused(false);
    preference.Reload();
    Check(!preference.IsPaused && preference.Warning is null && !new ClipboardCapturePreference(path).IsPaused,
        "A retomada explícita deve limpar a pausa de recuperação e persistir após recarga e reinício.");

    if (OperatingSystem.IsWindows())
    {
        using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var unreadable = new ClipboardCapturePreference(path);
            Check(unreadable.IsPaused && unreadable.Warning is not null,
                "Uma preferência bloqueada no arranque não deve ativar a captura.");
            unreadable.SetPaused(false);
            Check(unreadable.IsPaused, "A retomada sem conseguir gravar a preferência deve manter a pausa.");
        }

        var reopened = new ClipboardCapturePreference(path);
        Check(reopened.IsPaused && File.ReadAllBytes(path).SequenceEqual(previous),
            "Liberar o bloqueio preserva a preferência anterior e mantém a pausa de recuperação.");
        reopened.SetPaused(false);
        Check(!new ClipboardCapturePreference(path).IsPaused,
            "Uma nova retomada explícita após liberar o arquivo pode reativar a captura.");
    }
    Console.WriteLine("PASS: captura do Clipboard permanece pausada até retomada explícita após recarga ou reinício.");
}

static ClipboardJsonFile<List<ClipboardCacheItem>> CreateCacheFile(
    string path, long maximumBytes = ClipboardJsonStorage.MaximumFileBytes) =>
    new(path, "histórico", ClipboardJsonStorage.ValidItems, maximumBytes);

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
