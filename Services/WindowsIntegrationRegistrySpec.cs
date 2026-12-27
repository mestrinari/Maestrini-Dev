using System;
using System.Collections.Generic;
using System.IO;

namespace MaestriniDev.Services;

public sealed record RegistryEntrySpec(
    string SubKey,
    string? ValueName,
    string Value,
    bool DeleteKeyOnUninstall = false);

public sealed record WindowsRegistrationOptions(
    bool RegisterFileAssociations = true,
    bool RegisterContextMenu = true,
    bool RegisterAutostart = false);

public static class WindowsIntegrationRegistrySpec
{
    public const string AppDisplayName = "Maestrini Dev";
    public const string AppDescription = "Editor de notas, código, imagens e captura de tela.";
    public const string ExecutableName = "Maestrini Dev.exe";
    public const string CapabilitiesPath = @"Software\MaestriniDev\Capabilities";
    public const string RegisteredApplicationsPath = @"Software\RegisteredApplications";
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public const string TextFileProgId = "MaestriniDev.TextFile";
    public const string TaskNoteProgId = "MaestriniDev.TaskNote";
    public const string ImageFileProgId = "MaestriniDev.ImageFile";
    public const string ImageProjectProgId = "MaestriniDev.ImageProject";
    public const string KaraokePackageProgId = "MaestriniDev.KaraokePackage";
    public static IReadOnlyList<string> KaraokePackageExtensions { get; } = [".panda"];

    public static IReadOnlyList<string> TextExtensions { get; } =
    [
        ".txt", ".md", ".rtf", ".json", ".cs", ".js", ".jsx", ".ts", ".tsx", ".css",
        ".log", ".xml", ".yaml", ".yml"
    ];

    public static IReadOnlyList<string> TaskNoteExtensions { get; } =
    [
        ".manote"
    ];

    public static IReadOnlyList<string> ImageExtensions { get; } =
    [
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"
    ];

    public static IReadOnlyList<string> ImageProjectExtensions { get; } =
    [
        ".maimage"
    ];

    public static IReadOnlyList<RegistryEntrySpec> BuildCurrentUserEntries(
        string executablePath,
        WindowsRegistrationOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
            throw new ArgumentException("O caminho do executável é obrigatório.", nameof(executablePath));

        options ??= new WindowsRegistrationOptions();
        var entries = new List<RegistryEntrySpec>();
        var iconRef = $"\"{executablePath}\",0";

        if (options.RegisterFileAssociations)
        {
            AddProgId(entries, TextFileProgId, "Documento de Texto / Código (Maestrini Dev)", iconRef,
                $"\"{executablePath}\" --open-text \"%1\"");
            AddProgId(entries, TaskNoteProgId, "Nota de Tarefa Maestrini", iconRef,
                $"\"{executablePath}\" --open-tasknote \"%1\"");
            AddProgId(entries, ImageFileProgId, "Imagem (Maestrini Dev)", iconRef,
                $"\"{executablePath}\" --open-image \"%1\"");
            AddProgId(entries, ImageProjectProgId, "Projeto de Imagem Maestrini", iconRef,
                $"\"{executablePath}\" --open-image-project \"%1\"");
            AddProgId(entries, KaraokePackageProgId, "Pacote de karaokê Panda", KaraokeIconReference(executablePath),
                $"\"{executablePath}\" --open-karaoke \"%1\"");

            // Extensões proprietárias associadas diretamente
            entries.Add(new RegistryEntrySpec(@"Software\Classes\.manote", null, TaskNoteProgId));
            entries.Add(new RegistryEntrySpec(@"Software\Classes\.maimage", null, ImageProjectProgId));
            entries.Add(new RegistryEntrySpec(@"Software\Classes\.panda", null, KaraokePackageProgId));

            AddExtensionGroup(entries, TextExtensions, TextFileProgId);
            AddExtensionGroup(entries, TaskNoteExtensions, TaskNoteProgId);
            AddExtensionGroup(entries, ImageExtensions, ImageFileProgId);
            AddExtensionGroup(entries, ImageProjectExtensions, ImageProjectProgId);
            AddExtensionGroup(entries, KaraokePackageExtensions, KaraokePackageProgId);

            // Applications\<exe>
            var appKey = $@"Software\Classes\Applications\{ExecutableName}";
            entries.Add(new RegistryEntrySpec(appKey, "FriendlyAppName", AppDisplayName, DeleteKeyOnUninstall: true));
            entries.Add(new RegistryEntrySpec($@"{appKey}\shell\open\command", null, $"\"{executablePath}\" \"%1\""));

            foreach (var ext in EnumerateAllExtensions())
                entries.Add(new RegistryEntrySpec($@"{appKey}\SupportedTypes", ext, string.Empty));

            // Capabilities + RegisteredApplications (Aplicativos Padrão do Windows)
            entries.Add(new RegistryEntrySpec(CapabilitiesPath, "ApplicationName", AppDisplayName, DeleteKeyOnUninstall: true));
            entries.Add(new RegistryEntrySpec(CapabilitiesPath, "ApplicationDescription", AppDescription));

            foreach (var ext in TextExtensions)
                entries.Add(new RegistryEntrySpec($@"{CapabilitiesPath}\FileAssociations", ext, TextFileProgId));
            foreach (var ext in TaskNoteExtensions)
                entries.Add(new RegistryEntrySpec($@"{CapabilitiesPath}\FileAssociations", ext, TaskNoteProgId));
            foreach (var ext in ImageExtensions)
                entries.Add(new RegistryEntrySpec($@"{CapabilitiesPath}\FileAssociations", ext, ImageFileProgId));
            foreach (var ext in ImageProjectExtensions)
                entries.Add(new RegistryEntrySpec($@"{CapabilitiesPath}\FileAssociations", ext, ImageProjectProgId));
            foreach (var ext in KaraokePackageExtensions)
                entries.Add(new RegistryEntrySpec($@"{CapabilitiesPath}\FileAssociations", ext, KaraokePackageProgId));

            entries.Add(new RegistryEntrySpec(RegisteredApplicationsPath, AppDisplayName, CapabilitiesPath));
        }

        if (options.RegisterContextMenu)
        {
            const string textMenuKey = @"Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit";
            entries.Add(new RegistryEntrySpec(textMenuKey, null, "Editar no Maestrini Dev", DeleteKeyOnUninstall: true));
            entries.Add(new RegistryEntrySpec(textMenuKey, "Icon", iconRef));
            entries.Add(new RegistryEntrySpec($@"{textMenuKey}\command", null, $"\"{executablePath}\" --open-text \"%1\""));

            const string imageMenuKey = @"Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit";
            entries.Add(new RegistryEntrySpec(imageMenuKey, null, "Editar imagem no Maestrini Dev", DeleteKeyOnUninstall: true));
            entries.Add(new RegistryEntrySpec(imageMenuKey, "Icon", iconRef));
            entries.Add(new RegistryEntrySpec($@"{imageMenuKey}\command", null, $"\"{executablePath}\" --open-image \"%1\""));
        }

        if (options.RegisterAutostart)
        {
            entries.Add(new RegistryEntrySpec(RunKeyPath, AppDisplayName, $"\"{executablePath}\" --background"));
        }

        return entries;
    }

    public static IReadOnlyList<RegistryEntrySpec> BuildKaraokePackageEntries(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) throw new ArgumentException("Executável obrigatório.", nameof(executablePath));
        var entries = new List<RegistryEntrySpec>();
        AddProgId(entries, KaraokePackageProgId, "Pacote de karaokê Panda", KaraokeIconReference(executablePath),
            $"\"{executablePath}\" --open-karaoke \"%1\"");
        entries.Add(new RegistryEntrySpec(@"Software\Classes\.panda", null, KaraokePackageProgId));
        AddExtensionGroup(entries, KaraokePackageExtensions, KaraokePackageProgId);
        entries.Add(new RegistryEntrySpec($@"Software\Classes\Applications\{ExecutableName}\SupportedTypes", ".panda", ""));
        entries.Add(new RegistryEntrySpec(CapabilitiesPath, "ApplicationName", AppDisplayName));
        entries.Add(new RegistryEntrySpec(CapabilitiesPath, "ApplicationDescription", AppDescription));
        entries.Add(new RegistryEntrySpec($@"{CapabilitiesPath}\FileAssociations", ".panda", KaraokePackageProgId));
        entries.Add(new RegistryEntrySpec(RegisteredApplicationsPath, AppDisplayName, CapabilitiesPath));
        return entries;
    }

    private static string KaraokeIconReference(string executablePath)
    {
        var directory = Path.GetDirectoryName(executablePath);
        var path = Path.Combine(string.IsNullOrEmpty(directory) ? AppContext.BaseDirectory : directory, "assets", "Cantando.ico");
        return $"\"{path}\",0";
    }

    private static void AddProgId(
        List<RegistryEntrySpec> entries,
        string progId,
        string description,
        string iconRef,
        string command)
    {
        var baseKey = $@"Software\Classes\{progId}";
        entries.Add(new RegistryEntrySpec(baseKey, null, description, DeleteKeyOnUninstall: true));
        entries.Add(new RegistryEntrySpec($@"{baseKey}\DefaultIcon", null, iconRef));
        entries.Add(new RegistryEntrySpec($@"{baseKey}\shell\open\command", null, command));
    }

    private static void AddExtensionGroup(
        List<RegistryEntrySpec> entries,
        IEnumerable<string> extensions,
        string progId)
    {
        foreach (var ext in extensions)
        {
            entries.Add(new RegistryEntrySpec($@"Software\Classes\{ext}\OpenWithProgids", progId, string.Empty));
        }
    }

    private static IEnumerable<string> EnumerateAllExtensions()
    {
        foreach (var ext in TextExtensions) yield return ext;
        foreach (var ext in TaskNoteExtensions) yield return ext;
        foreach (var ext in ImageExtensions) yield return ext;
        foreach (var ext in ImageProjectExtensions) yield return ext;
        foreach (var ext in KaraokePackageExtensions) yield return ext;
    }
}

