using MaestriniDev.Models;
using MaestriniDev.Services;

var root = Directory.CreateTempSubdirectory("maestrini-tasknotes-");
try
{
    await ConcurrentSavesPreserveBothVersions(Path.Combine(root.FullName, "concorrencia"));
    SaveAsProtectsAnExistingNote(Path.Combine(root.FullName, "destino"));
    DeletedNoteRequiresExplicitOverwrite(Path.Combine(root.FullName, "exclusao"));
    UndoAndRedoPreserveAnotherDraft(Path.Combine(root.FullName, "historico"));
    ReloadPreservesAnotherDraft(Path.Combine(root.FullName, "recarga"));
    DiscardOnlyRemovesTheOfferedDraft(Path.Combine(root.FullName, "descarte"));
    await SlowRecoveryDoesNotBlockEdits(Path.Combine(root.FullName, "gravador"));
    DelayedDraftCannotReplaceNewerDraft(Path.Combine(root.FullName, "ordem"));
    UndoCapturesARecentDraft(Path.Combine(root.FullName, "revisao"));
    CloseDetectsFailureOfBothWrites(Path.Combine(root.FullName, "falha"));
    await AsyncCloseWaitsForActiveSave(Path.Combine(root.FullName, "fechamento"));
    ImageProjectionIsOneNoteMutation(Path.Combine(root.FullName, "projecao"));
    await QueuedSaveUsesTheNewDestination(Path.Combine(root.FullName, "salvar-como"));
    CancelingNotesScanStopsReading(Path.Combine(root.FullName, "listagem"));
    await ReloadPreservesEditsMadeDuringRead(Path.Combine(root.FullName, "recarga-em-uso"));
    await ReloadRejectsAnotherNote(Path.Combine(root.FullName, "identidade"));
    OpenSavedNoteRejectsReplacedFile(Path.Combine(root.FullName, "abrir-identidade"));
    await QueuedReloadRejectsOldPath(Path.Combine(root.FullName, "recarga-caminho"));
    await MarkdownExportUsesConfirmedSnapshot(Path.Combine(root.FullName, "markdown"));
    await MarkdownExportPreservesExistingFilesOnFailure(Path.Combine(root.FullName, "markdown-falha"));
    NoteDraftBaseline.Run(Path.Combine(root.FullName, "editor-drafts"));
    NoteFileSafetyChecks.Run(Path.Combine(root.FullName, "editor-files"));
}
finally
{
    root.Delete(recursive: true);
}

static void OpenSavedNoteRejectsReplacedFile(string directory)
{
    var store = new TaskNoteStore(directory);
    var original = TaskNoteDocument.Create("Tarefa original");
    var path = store.Save(original);
    using var active = TaskNoteSession.OpenShared(path, store, expectedId: original.Id);

    var replacement = TaskNoteDocument.Create("Outra tarefa");
    store.Save(path, replacement);
    var rejected = false;
    try
    {
        using var unexpected = TaskNoteSession.OpenShared(path, store, expectedId: original.Id);
    }
    catch (InvalidDataException error) when (error.Message.Contains("outra tarefa", StringComparison.Ordinal))
    {
        rejected = true;
    }
    Check(rejected && store.Load(path).Id == replacement.Id,
        "A abertura deve recusar o arquivo substituto mesmo se a sessão original já estiver aberta.");

    store.Save(path, original);
    Check(ReferenceEquals(TaskNoteSession.OpenShared(path, store, expectedId: original.Id), active),
        "Restaurar o arquivo original permite retornar à sessão já aberta.");
    Console.WriteLine("PASS: abertura por identidade valida o arquivo atual e aceita a tarefa restaurada.");
}

static async Task ConcurrentSavesPreserveBothVersions(string directory)
{
    var storeA = new TaskNoteStore(directory);
    var storeB = new TaskNoteStore(directory);
    using var initial = TaskNoteSession.CreateNew(storeA, "Versão inicial");
    var path = initial.Save();
    using var first = TaskNoteSession.LoadIsolated(path, storeA);
    using var second = TaskNoteSession.LoadIsolated(path, storeB);

    first.SetNotes("Edição A");
    second.SetNotes("Edição B");
    second.FlushPendingRecovery();

    var firstWriting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var secondSaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var releaseWrite = new ManualResetEventSlim();
    storeA.WriteInterceptor = (_, _) =>
    {
        firstWriting.SetResult();
        if (!releaseWrite.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("A primeira gravação não foi liberada pelo teste.");
    };
    second.Changed += (_, _) =>
    {
        if (second.SaveState == TaskNoteSaveState.Saving)
            secondSaving.TrySetResult();
    };

    var firstSave = first.SaveAsync();
    Task<bool>? secondSave = null;
    try
    {
        await firstWriting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        secondSave = second.SaveAsync();
        await secondSaving.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // SaveRecovery already holds the conflicting draft. It must survive the first commit.
        Check(storeA.TryLoadRecovery(second.Document.Id)?.Document.Notes == "Edição B",
            "A edição concorrente deve estar presente na recuperação antes do commit.");
    }
    finally
    {
        releaseWrite.Set();
        await firstSave.WaitAsync(TimeSpan.FromSeconds(10));
        if (secondSave is not null)
            await secondSave.WaitAsync(TimeSpan.FromSeconds(10));
    }

    Check(await firstSave && secondSave is not null && !await secondSave,
        "Somente a primeira gravação deve ser confirmada.");
    Check(second.HasExternalConflict && second.IsDirty && second.SaveState == TaskNoteSaveState.Failed,
        "A sessão rejeitada deve sinalizar conflito e continuar pendente.");
    Check(storeA.Load(path).Notes == "Edição A", "A revisão gravada deve permanecer no arquivo.");
    Check(second.Document.Notes == "Edição B" &&
          storeB.TryLoadRecovery(second.Document.Id)?.Document.Notes == "Edição B",
        "A edição rejeitada deve permanecer na sessão e no arquivo de recuperação.");
    Console.WriteLine("PASS: gravações concorrentes preservam o documento salvo e a edição pendente.");
}

static void SaveAsProtectsAnExistingNote(string directory)
{
    var store = new TaskNoteStore(directory);
    using var first = TaskNoteSession.CreateNew(store, "Primeira nota");
    using var second = TaskNoteSession.CreateNew(store, "Outra nota");
    var firstPath = first.Save();
    var secondPath = second.Save();

    var saved = first.TrySave(out _, secondPath);
    Check(!saved && first.HasExternalConflict, "Salvar em outro destino deveria sinalizar conflito.");
    Check(store.Load(secondPath).Id == second.Document.Id && first.FilePath == firstPath,
        "Salvar em outro destino sem confirmação deve preservar a nota já registrada.");
    Console.WriteLine("PASS: Salvar como protege outro documento que já existe.");
}

static void DeletedNoteRequiresExplicitOverwrite(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Nota removida externamente");
    var path = note.Save();
    note.SetNotes("Edição pendente");
    File.Delete(path);

    Check(!note.TrySave(out _) && note.HasExternalConflict && !File.Exists(path),
        "Uma nota removida externamente não deve ser recriada por autosave.");
    Check(store.TryLoadRecovery(note.Document.Id)?.Document.Notes == "Edição pendente",
        "A remoção externa deve preservar o rascunho.");
    Check(note.TrySave(out _, forceOverwrite: true) && store.Load(path).Notes == "Edição pendente",
        "A confirmação explícita deve permitir a recriação.");
    Check(store.TryLoadRecovery(note.Document.Id) is null,
        "A recuperação da revisão gravada deve ser limpa.");
    Console.WriteLine("PASS: remoção externa exige confirmação e preserva a recuperação.");
}

static void UndoAndRedoPreserveAnotherDraft(string directory)
{
    var store = new TaskNoteStore(directory);
    using var first = TaskNoteSession.CreateNew(store, "Histórico");
    var path = first.Save();
    using var second = TaskNoteSession.LoadIsolated(path, store);

    first.SetNotes("Edição A");
    second.SetNotes("Edição B");
    second.FlushPendingRecovery();
    Check(first.Undo() && !first.IsDirty, "Desfazer deveria devolver a primeira sessão à versão salva.");
    first.FlushPendingRecovery();
    Check(store.TryLoadRecovery(first.Document.Id)?.Document.Notes == "Edição B",
        "Desfazer não deve apagar a edição pendente de outra sessão.");

    first.SetNotes("Versão que será salva");
    first.Save();
    Check(first.Undo() && first.IsDirty, "Desfazer deveria recuperar a versão anterior.");
    second.SetNotes("Outra edição B");
    second.FlushPendingRecovery();
    Check(first.Redo() && !first.IsDirty, "Refazer deveria devolver a primeira sessão à versão salva.");
    first.FlushPendingRecovery();
    Check(store.TryLoadRecovery(first.Document.Id)?.Document.Notes == "Outra edição B",
        "Refazer não deve apagar o rascunho de outra sessão.");
    Console.WriteLine("PASS: desfazer e refazer preservam recuperação divergente.");
}

static void ReloadPreservesAnotherDraft(string directory)
{
    var store = new TaskNoteStore(directory);
    using var first = TaskNoteSession.CreateNew(store, "Recarga");
    var path = first.Save();
    using var second = TaskNoteSession.LoadIsolated(path, store);

    first.SetNotes("Edição A");
    second.SetNotes("Edição B");
    second.FlushPendingRecovery();
    first.ReloadFromDisk();

    Check(!first.IsDirty && first.CanUndo, "Recarregar deve restaurar a nota e preservar a edição anterior no histórico.");
    Check(store.TryLoadRecovery(first.Document.Id)?.Document.Notes == "Edição B" &&
        first.PendingRecoveryDocument?.Notes == "Edição B", "A recarga deve preservar e reconhecer a recuperação divergente.");
    Console.WriteLine("PASS: recarregar preserva a recuperação de outra sessão.");
}

static void DiscardOnlyRemovesTheOfferedDraft(string directory)
{
    var store = new TaskNoteStore(directory);
    using var original = TaskNoteSession.CreateNew(store, "Descarte");
    var path = original.Save();
    original.SetNotes("Rascunho inicial");
    original.FlushPendingRecovery();
    using var reopened = TaskNoteSession.LoadIsolated(path, store);
    Check(reopened.PendingRecoveryDocument?.Notes == "Rascunho inicial", "A sessão deve encontrar o rascunho inicial.");

    original.SetNotes("Rascunho mais recente");
    original.FlushPendingRecovery();
    reopened.DiscardPendingRecovery();
    Check(reopened.PendingRecoveryDocument?.Notes == "Rascunho mais recente" &&
        store.TryLoadRecovery(original.Document.Id)?.Document.Notes == "Rascunho mais recente",
        "Descartar um rascunho antigo deve preservar e apresentar o rascunho mais recente.");

    reopened.DiscardPendingRecovery();
    Check(!reopened.HasPendingRecovery && store.TryLoadRecovery(original.Document.Id) == null,
        "O descarte explícito deve remover o rascunho que acabou de ser apresentado.");
    Console.WriteLine("PASS: descarte atua somente sobre o rascunho apresentado.");
}

static async Task SlowRecoveryDoesNotBlockEdits(string directory)
{
    var store = new TaskNoteStore(directory);
    using var session = TaskNoteSession.CreateNew(store, "Recuperação assíncrona");
    session.Save();
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    var writes = new List<string>();
    store.RecoveryWriteInterceptor = draft =>
    {
        writes.Add(draft.Document.Notes);
        if (writes.Count != 1)
            return;
        started.SetResult();
        if (!release.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("O gravador de teste não foi liberado.");
    };

    try
    {
        await Task.Run(() => session.SetNotes("A")).WaitAsync(TimeSpan.FromSeconds(5));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Run(() =>
        {
            session.SetNotes("B");
            session.SetNotes("C");
        }).WaitAsync(TimeSpan.FromSeconds(5));
        Check(session.Document.Notes == "C", "O disco ocupado não deve bloquear novas edições.");
    }
    finally
    {
        release.Set();
    }

    session.FlushPendingRecovery();
    Check(writes.SequenceEqual(new[] { "A", "C" }), "Somente o rascunho mais recente do lote deve ser gravado.");
    Check(store.TryLoadRecovery(session.Document.Id)?.Document.Notes == "C", "O último rascunho deve chegar ao disco.");
    Check(session.FlushOnClose() && store.TryLoadRecovery(session.Document.Id) == null,
        "Fechar com sucesso deve salvar a edição final e limpar o rascunho.");
    Console.WriteLine("PASS: recuperação não bloqueia a edição e mantém somente o último rascunho pendente.");
}

static void DelayedDraftCannotReplaceNewerDraft(string directory)
{
    var store = new TaskNoteStore(directory);
    using var session = TaskNoteSession.CreateNew(store, "Ordem das gravações");
    var document = session.Document;
    var captured = document.UpdatedAt;
    Check(store.TrySaveRecovery(new TaskNoteRecoverySnapshot(document.Id, null, captured.AddSeconds(1), document with { Notes = "Mais recente" })),
        "O rascunho mais recente deveria gravar.");
    Check(!store.TrySaveRecovery(new TaskNoteRecoverySnapshot(document.Id, null, captured, document with { Notes = "Antigo" })),
        "A sessão deve saber que o rascunho antigo não foi persistido.");
    Check(store.TryLoadRecovery(document.Id)?.Document.Notes == "Mais recente", "Um worker atrasado não deve sobrescrever um rascunho mais recente.");
    Console.WriteLine("PASS: gravação atrasada preserva o rascunho capturado depois.");
}

static void UndoCapturesARecentDraft(string directory)
{
    var store = new TaskNoteStore(directory);
    using var session = TaskNoteSession.CreateNew(store, "Revisão de recuperação");
    session.Save();
    session.SetNotes("Primeira edição");
    session.SetNotes("Segunda edição");
    session.FlushPendingRecovery();
    Check(session.Undo() && session.IsDirty, "Desfazer deve manter a primeira edição pendente.");
    session.FlushPendingRecovery();
    Check(store.TryLoadRecovery(session.Document.Id)?.Document.Notes == "Primeira edição",
        "Um desfazer recente deve gravar a edição recuperada mesmo se o documento tiver data antiga.");
    Console.WriteLine("PASS: desfazer registra um novo rascunho para o conteúdo recuperado.");
}

static void CloseDetectsFailureOfBothWrites(string directory)
{
    var store = new TaskNoteStore(directory);
    using var session = TaskNoteSession.CreateNew(store, "Falha de recuperação");
    session.Save();
    session.SetNotes("Rascunho na memória");
    store.WriteInterceptor = (_, _) => throw new IOException("Gravação simulada");
    store.RecoveryWriteInterceptor = _ => throw new IOException("Recuperação simulada");

    Check(!session.FlushOnClose() && session.RecoveryWriteFailed && session.IsDirty,
        "O fechamento deve detectar que as duas gravações falharam e manter a edição na memória.");

    store.RecoveryWriteInterceptor = null;
    Check(!session.FlushOnClose() && !session.RecoveryWriteFailed && store.TryLoadRecovery(session.Document.Id)?.Document.Notes == "Rascunho na memória",
        "Após liberar a recuperação, uma nova tentativa deve preservar o rascunho.");
    Console.WriteLine("PASS: falha dupla de gravação é sinalizada antes do fechamento.");
}

static async Task AsyncCloseWaitsForActiveSave(string directory)
{
    var store = new TaskNoteStore(directory);
    using var session = TaskNoteSession.CreateNew(store, "Fechamento assíncrono");
    var path = session.Save();
    session.SetNotes("Primeira edição");

    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    var writes = 0;
    store.WriteInterceptor = (_, _) =>
    {
        if (Interlocked.Increment(ref writes) != 1)
            return;

        started.SetResult();
        if (!release.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("A gravação não foi liberada.");
    };

    var saving = session.SaveAsync();
    Task<bool> closing;
    try
    {
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!session.CanCloseWithoutFlush(), "Uma gravação em curso exige fechamento assíncrono.");
        session.SetNotes("Última edição");
        closing = session.FlushOnCloseAsync();
        Check(!closing.IsCompleted, "Fechar deve esperar a gravação ativa sem bloquear a chamada.");
    }
    finally
    {
        release.Set();
    }

    Check(await saving.WaitAsync(TimeSpan.FromSeconds(5)) && await closing.WaitAsync(TimeSpan.FromSeconds(5)),
        "A gravação ativa e o fechamento devem terminar.");
    Check(store.Load(path).Notes == "Última edição" && session.CanCloseWithoutFlush(),
        "A edição criada durante a primeira gravação deve chegar ao disco antes de fechar.");
    Console.WriteLine("PASS: fechamento assíncrono aguarda a gravação ativa e salva a edição mais recente.");
}

static void ImageProjectionIsOneNoteMutation(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Projeção de imagem");
    var completed = note.AddChecklistItem("Original");
    note.SetChecklistItemDone(completed.Id, true);
    var link = note.AddOrUpdateImageLink(new TaskNoteImageLink
    {
        Id = Guid.NewGuid(), Title = "Imagem", FilePath = Path.Combine(directory, "imagem.maimage")
    });

    var addedId = Guid.NewGuid();
    note.ApplyImageProjection(
        [completed with { Text = "Atualizado", Done = false }, new TaskNoteChecklistItem { Id = addedId, Text = "Novo" }],
        link with { LayerCount = 2 }, source: null);

    Check(note.Document.Checklist[0].Text == "Atualizado" && note.Document.Checklist[0].Done &&
          note.Document.Checklist.Any(item => item.Id == addedId) && note.Document.Images.Single().LayerCount == 2,
        "A projeção deve atualizar checklist e link sem alterar a conclusão dos itens existentes.");
    Check(note.Undo() && note.Document.Checklist.Count == 1 && note.Document.Checklist[0].Text == "Original" &&
          note.Document.Images.Single().LayerCount == 0,
        "Desfazer deve restaurar o checklist e o link juntos.");
    Console.WriteLine("PASS: passos e metadados da imagem entram na nota em uma única alteração.");
}

static async Task QueuedSaveUsesTheNewDestination(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Salvar em sequência");
    var originalPath = note.Save();
    var newPath = Path.Combine(directory, "novo.manote");
    note.SetNotes("Primeira versão no novo caminho");
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    store.WriteInterceptor = (_, _) =>
    {
        if (!started.TrySetResult())
            return;
        if (!release.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("A gravação de teste não foi liberada.");
    };

    var saveAs = note.SaveAsync(newPath);
    Task<bool> queuedSave;
    try
    {
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        note.SetNotes("Edição enquanto Salvar como gravava");
        queuedSave = note.SaveAsync();
    }
    finally
    {
        release.Set();
    }

    Check(await saveAs.WaitAsync(TimeSpan.FromSeconds(5)) && await queuedSave.WaitAsync(TimeSpan.FromSeconds(5)),
        "Os dois salvamentos devem terminar.");
    Check(store.Load(newPath).Notes == "Edição enquanto Salvar como gravava" &&
          store.Load(originalPath).Notes == "" && note.FilePath == newPath,
        "Salvar após Salvar como deve gravar a revisão nova no destino novo e preservar o original.");
    Console.WriteLine("PASS: salvamento enfileirado usa o destino confirmado por Salvar como.");
}

static void CancelingNotesScanStopsReading(string directory)
{
    var store = new TaskNoteStore(directory);
    store.Save(TaskNoteDocument.Create("Primeira"));
    store.Save(TaskNoteDocument.Create("Segunda"));

    using var cancellation = new CancellationTokenSource();
    var reads = 0;
    store.ListReadInterceptor = _ =>
    {
        reads++;
        cancellation.Cancel();
    };
    try
    {
        store.LoadAll(cancellation.Token);
        throw new InvalidOperationException("A leitura cancelada não deveria publicar resultados.");
    }
    catch (OperationCanceledException)
    {
        Check(reads == 1, "O cancelamento deve interromper a leitura antes da próxima nota.");
    }

    store.ListReadInterceptor = null;
    Check(store.LoadAll().Notes.Count == 2, "Cancelar a leitura deve preservar todos os arquivos.");
    Console.WriteLine("PASS: cancelar a listagem interrompe novas leituras e preserva os arquivos.");
}

static async Task ReloadPreservesEditsMadeDuringRead(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Recarga em segundo plano");
    var path = note.Save();
    store.Save(path, note.Document with { Notes = "Versão externa" });
    note.SetNotes("Edição antes da recarga");

    var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    store.ReadInterceptor = _ =>
    {
        reading.SetResult();
        if (!release.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("A leitura de teste não foi liberada.");
    };
    var reload = note.ReloadFromDiskAsync();
    try
    {
        await reading.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!reload.IsCompleted, "Recarregar deve retornar antes do disco terminar.");
        note.SetNotes("Edição feita durante a recarga");
    }
    finally
    {
        release.Set();
    }

    Check(!await reload.WaitAsync(TimeSpan.FromSeconds(5)) && note.IsDirty &&
          note.Document.Notes == "Edição feita durante a recarga", "A leitura antiga não deve substituir a nova edição.");
    note.FlushPendingRecovery();
    Check(store.TryLoadRecovery(note.Document.Id)?.Document.Notes == "Edição feita durante a recarga",
        "O rascunho da edição preservada deve permanecer recuperável.");

    store.ReadInterceptor = null;
    Check(await note.ReloadFromDiskAsync() && note.Document.Notes == "Versão externa",
        "Uma nova recarga explícita deve aplicar a versão externa.");
    Check(note.Undo() && note.Document.Notes == "Edição feita durante a recarga",
        "Desfazer deve recuperar a edição anterior à recarga confirmada.");
    Console.WriteLine("PASS: recarga em segundo plano preserva novas edições e o histórico.");
}

static async Task ReloadRejectsAnotherNote(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Nota original");
    var path = note.Save();
    var originalId = note.Document.Id;
    var other = TaskNoteDocument.Create("Outro documento");
    store.Save(path, other);
    note.SetNotes("Edição que deve permanecer");

    try
    {
        await note.ReloadFromDiskAsync();
        throw new InvalidOperationException("A recarga deveria rejeitar outro identificador.");
    }
    catch (TaskNoteConcurrencyException)
    {
        Check(note.Document.Id == originalId && note.IsDirty && store.Load(path).Id == other.Id,
            "O arquivo substituído e a edição da sessão devem permanecer intactos.");
    }

    Console.WriteLine("PASS: recarregar recusa outro documento sem trocar a identidade da sessão.");
}

static async Task QueuedReloadRejectsOldPath(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Recarga após Salvar como");
    var oldPath = note.Save();
    var newPath = Path.Combine(directory, "novo.manote");
    note.SetNotes("Versão que deve permanecer no novo destino");
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    store.WriteInterceptor = (_, _) =>
    {
        started.SetResult();
        if (!release.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("A gravação de teste não foi liberada.");
    };

    var save = note.SaveAsync(newPath);
    Task<bool> reload;
    try
    {
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        reload = note.ReloadFromDiskAsync();
        Check(!reload.IsCompleted, "A recarga deve aguardar o salvamento já em curso.");
    }
    finally
    {
        release.Set();
    }

    Check(await save.WaitAsync(TimeSpan.FromSeconds(5)) && !await reload.WaitAsync(TimeSpan.FromSeconds(5)),
        "O salvamento deve terminar e a recarga do caminho antigo deve ser descartada.");
    Check(note.FilePath == newPath && note.Document.Notes == "Versão que deve permanecer no novo destino" &&
          store.Load(oldPath).Notes == "", "A recarga enfileirada não deve substituir a versão do novo arquivo.");
    Console.WriteLine("PASS: recarga enfileirada respeita a mudança de destino de Salvar como.");
}

static async Task MarkdownExportUsesConfirmedSnapshot(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Exportação Markdown");
    var source = note.Save();
    note.SetNotes("Versão escolhida para exportação");
    var target = Path.Combine(directory, "nota.md");

    var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var release = new ManualResetEventSlim();
    store.WriteInterceptor = (_, _) =>
    {
        writing.SetResult();
        if (!release.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("A gravação do Markdown de teste não foi liberada.");
    };
    var export = store.ExportMarkdownToFileAsync(target, note.Document);
    try
    {
        await writing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!export.IsCompleted, "A exportação deve devolver controle enquanto a gravação está em curso.");
        note.SetNotes("Edição feita durante a exportação");
    }
    finally
    {
        release.Set();
    }

    await export.WaitAsync(TimeSpan.FromSeconds(5));
    var markdown = File.ReadAllText(target);
    Check(markdown.Contains("Versão escolhida para exportação", StringComparison.Ordinal) &&
          !markdown.Contains("Edição feita durante a exportação", StringComparison.Ordinal),
        "O Markdown deve conter a revisão escolhida.");
    Check(note.IsDirty && store.Load(source).Notes == "",
        "Exportar Markdown não deve alterar o estado de salvamento nem o .manote.");
    Console.WriteLine("PASS: exportação em segundo plano preserva a versão escolhida e a nota de origem.");
}

static async Task MarkdownExportPreservesExistingFilesOnFailure(string directory)
{
    var store = new TaskNoteStore(directory);
    using var note = TaskNoteSession.CreateNew(store, "Proteção da exportação");
    var source = note.Save();
    var image = Path.Combine(directory, "projeto.maimage");
    var target = Path.Combine(directory, "nota.md");
    File.WriteAllText(image, "Projeto de teste");
    File.WriteAllText(target, "Markdown anterior");

    foreach (var reserved in new[] { source, image })
    {
        try
        {
            await store.ExportMarkdownToFileAsync(reserved, note.Document);
            throw new InvalidOperationException("A exportação deveria recusar o formato de destino.");
        }
        catch (ArgumentException)
        {
        }
    }

    store.WriteInterceptor = (_, _) => throw new IOException("Falha simulada na exportação");
    try
    {
        await store.ExportMarkdownToFileAsync(target, note.Document);
        throw new InvalidOperationException("A exportação deveria sinalizar a falha de gravação.");
    }
    catch (IOException)
    {
    }

    Check(store.Load(source).Id == note.Document.Id && File.ReadAllText(image) == "Projeto de teste" &&
          File.ReadAllText(target) == "Markdown anterior" && !Directory.EnumerateFiles(directory, "*.tmp").Any(),
        "Formatos reservados e exportação anterior devem ser preservados mesmo quando a gravação falha.");
    Console.WriteLine("PASS: exportação recusa .manote e .maimage e preserva o destino anterior quando falha.");
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
