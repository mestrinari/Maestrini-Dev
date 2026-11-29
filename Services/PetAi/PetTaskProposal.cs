using System.IO;
using MaestriniDev.Models;

namespace MaestriniDev.Services.PetAi;

internal sealed class PetTaskProposal
{
    private readonly TaskNoteDocument _document;
    private readonly long _transcriptRevision;
    private int _confirmationHandled;

    private PetTaskProposal(TaskNoteDocument document, long transcriptRevision)
    {
        _document = document;
        _transcriptRevision = transcriptRevision;
    }

    public static bool CanCreate(PetReply reply) =>
        reply.Action == "create_task" && !string.IsNullOrWhiteSpace(reply.Title) && reply.Title.Length <= 500 &&
        reply.Steps is { Length: <= 30 } && reply.Steps.All(step =>
            !string.IsNullOrWhiteSpace(step) && step.Length <= 500);

    public static PetTaskProposal Create(PetReply reply, string transcript, long transcriptRevision)
    {
        if (!CanCreate(reply))
            throw new InvalidOperationException("A resposta não contém uma proposta de tarefa válida.");

        var document = TaskNoteDocument.Create(reply.Title, notes: transcript) with
        {
            Checklist = reply.Steps.Select(step => new TaskNoteChecklistItem
            {
                Id = Guid.NewGuid(),
                Text = step.Trim()
            }).ToArray()
        };
        return new PetTaskProposal(document, transcriptRevision);
    }

    public string Preview => _document.Title + Environment.NewLine + Environment.NewLine +
        string.Join(Environment.NewLine, _document.Checklist.Select((step, index) => $"{index + 1}. {step.Text}"));

    public string NotesPreview => _document.Notes;

    public async Task<(string Path, string Title)?> SaveConfirmedAsync(
        TaskNoteStore store, long currentRevision, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _confirmationHandled, 1) != 0)
            return null;

        cancellationToken.ThrowIfCancellationRequested();
        if (currentRevision != _transcriptRevision)
            return null;

        var path = store.GetPath(_document.Id);
        try
        {
            await Task.Run(() => store.SaveIfUnchanged(path, _document, expectedOnDisk: null, forceOverwrite: false,
                cancellationToken: cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested && error is IOException or UnauthorizedAccessException)
        {
            Volatile.Write(ref _confirmationHandled, 0);
            throw;
        }

        return (path, _document.Title);
    }
}
