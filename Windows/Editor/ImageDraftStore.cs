using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace MaestriniDev.Windows;

internal sealed class ImageDraftStore(string? directory = null, Action<ImageDocument>? beforeWrite = null)
{
    private readonly object _sync = new();
    private readonly List<WriteRequest> _pending = [];
    private WriteRequest? _active;
    private Task? _writer;
    private (string Id, string Revision)? _lastSaved;

    public string DirectoryPath { get; } = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "ImageEditor", "Drafts");

    public Task<bool> SaveAsync(ImageDocument document)
    {
        lock (_sync)
        {
            var index = _pending.FindIndex(request => request.Document.Id == document.Id);
            if (index >= 0 && _pending[index].Document.Revision == document.Revision)
                return _pending[index].Completion.Task;

            if (_active is { } active && active.Document.Id == document.Id &&
                active.Document.Revision == document.Revision && !active.Completion.Task.IsCompleted)
            {
                if (index >= 0)
                {
                    _pending[index].Completion.SetResult(false);
                    _pending.RemoveAt(index);
                }
                return active.Completion.Task;
            }

            var next = new WriteRequest(document.Clone());
            if (index >= 0)
            {
                _pending[index].Completion.SetResult(false);
                _pending[index] = next;
            }
            else
            {
                _pending.Add(next);
            }

            _writer ??= Task.Run(Drain);
            return next.Completion.Task;
        }
    }

    public void FinishPendingWrites()
    {
        Task? writer;
        lock (_sync)
            writer = _writer;
        writer?.GetAwaiter().GetResult();
    }

    public void FinishBeforeProjectSave(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(DirectoryPath)), StringComparison.OrdinalIgnoreCase))
            return;

        FinishPendingWrites();
        _lastSaved = null;
    }

    private void Drain()
    {
        while (true)
        {
            WriteRequest request;
            lock (_sync)
            {
                if (_pending.Count == 0)
                {
                    _active = null;
                    _writer = null;
                    return;
                }

                _active = request = _pending[0];
                _pending.RemoveAt(0);
            }

            try { request.Completion.SetResult(Save(request.Document)); }
            catch (Exception error) { request.Completion.SetException(error); }
        }
    }

    private bool Save(ImageDocument document)
    {
        if (!Guid.TryParseExact(document.Id, "N", out _))
            throw new InvalidDataException("Identidade do documento inválida.");

        var path = Path.Combine(DirectoryPath, document.Id + ".maimage");
        var revision = (document.Id, document.Revision);
        if (_lastSaved == revision && File.Exists(path))
            return false;

        beforeWrite?.Invoke(document);
        ImageFiles.Save(path, document, notifyProjectSaved: false);
        _lastSaved = revision;
        return true;
    }

    private sealed class WriteRequest(ImageDocument document)
    {
        public ImageDocument Document { get; } = document;
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
