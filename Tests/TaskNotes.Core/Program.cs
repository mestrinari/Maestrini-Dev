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
}
finally
{
    root.Delete(recursive: true);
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
    Check(first.Undo() && !first.IsDirty, "Desfazer deveria devolver a primeira sessão à versão salva.");
    Check(store.TryLoadRecovery(first.Document.Id)?.Document.Notes == "Edição B",
        "Desfazer não deve apagar a edição pendente de outra sessão.");

    first.SetNotes("Versão que será salva");
    first.Save();
    Check(first.Undo() && first.IsDirty, "Desfazer deveria recuperar a versão anterior.");
    second.SetNotes("Outra edição B");
    Check(first.Redo() && !first.IsDirty, "Refazer deveria devolver a primeira sessão à versão salva.");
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
    using var reopened = TaskNoteSession.LoadIsolated(path, store);
    Check(reopened.PendingRecoveryDocument?.Notes == "Rascunho inicial", "A sessão deve encontrar o rascunho inicial.");

    original.SetNotes("Rascunho mais recente");
    reopened.DiscardPendingRecovery();
    Check(reopened.PendingRecoveryDocument?.Notes == "Rascunho mais recente" &&
        store.TryLoadRecovery(original.Document.Id)?.Document.Notes == "Rascunho mais recente",
        "Descartar um rascunho antigo deve preservar e apresentar o rascunho mais recente.");

    reopened.DiscardPendingRecovery();
    Check(!reopened.HasPendingRecovery && store.TryLoadRecovery(original.Document.Id) == null,
        "O descarte explícito deve remover o rascunho que acabou de ser apresentado.");
    Console.WriteLine("PASS: descarte atua somente sobre o rascunho apresentado.");
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
