using System;
using System.IO;

namespace MaestriniDev.Windows;

internal sealed class ImageDraftStore(string? directory = null)
{
    private (string Id, string Revision)? _lastSaved;

    public string DirectoryPath { get; } = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "ImageEditor", "Drafts");

    public bool Save(ImageDocument document)
    {
        if (!Guid.TryParseExact(document.Id, "N", out _))
            throw new InvalidDataException("Identidade do documento inválida.");

        var path = Path.Combine(DirectoryPath, document.Id + ".maimage");
        var revision = (document.Id, document.Revision);
        if (_lastSaved == revision && File.Exists(path))
            return false;

        ImageFiles.Save(path, document, notifyProjectSaved: false);
        _lastSaved = revision;
        return true;
    }
}
