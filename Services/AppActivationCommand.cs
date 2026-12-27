using System;
using System.Collections.Generic;
using System.IO;

namespace MaestriniDev.Services;

public enum AppActivationKind
{
    Default,
    Background,
    OpenText,
    OpenTaskNote,
    OpenImage,
    OpenImageProject,
    CaptureRegion,
    CaptureFullscreen,
    OpenKaraokePackage
}

public sealed record AppActivationRequest(AppActivationKind Kind, string? FilePath = null);

public sealed record AppActivationPlan(bool StartBackground, IReadOnlyList<AppActivationRequest> Requests);

public static class AppActivationCommand
{
    private static readonly HashSet<string> TaskNoteExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".manote"
    };

    private static readonly HashSet<string> ImageProjectExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".maimage"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".rtf", ".json", ".cs", ".js", ".jsx", ".ts", ".tsx", ".css",
        ".log", ".xml", ".yaml", ".yml"
    };

    public static AppActivationKind ClassifyPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return AppActivationKind.OpenText;

        var ext = Path.GetExtension(path);
        if (ext.Equals(".panda", StringComparison.OrdinalIgnoreCase))
            return AppActivationKind.OpenKaraokePackage;
        if (TaskNoteExtensions.Contains(ext))
            return AppActivationKind.OpenTaskNote;
        if (ImageProjectExtensions.Contains(ext))
            return AppActivationKind.OpenImageProject;
        if (ImageExtensions.Contains(ext))
            return AppActivationKind.OpenImage;
        if (TextExtensions.Contains(ext))
            return AppActivationKind.OpenText;

        return AppActivationKind.OpenText;
    }

    public static AppActivationPlan Parse(IEnumerable<string>? args, string? workingDirectory = null)
    {
        var startBackground = false;
        var requests = new List<AppActivationRequest>();
        var list = args is null ? Array.Empty<string>() : new List<string>(args).ToArray();

        for (var i = 0; i < list.Length; i++)
        {
            var token = list[i]?.Trim();
            if (string.IsNullOrEmpty(token))
                continue;

            if (token.Equals("--background", StringComparison.OrdinalIgnoreCase))
            {
                startBackground = true;
                continue;
            }

            if (token.Equals("--capture-region", StringComparison.OrdinalIgnoreCase))
            {
                requests.Add(new AppActivationRequest(AppActivationKind.CaptureRegion));
                continue;
            }

            if (token.Equals("--capture-fullscreen", StringComparison.OrdinalIgnoreCase))
            {
                requests.Add(new AppActivationRequest(AppActivationKind.CaptureFullscreen));
                continue;
            }

            if (TryMatchPathFlag(token, list, ref i, "--open-text", out var textPath))
            {
                if (!string.IsNullOrEmpty(textPath))
                    requests.Add(new AppActivationRequest(AppActivationKind.OpenText, NormalizePath(textPath, workingDirectory)));
                continue;
            }

            if (TryMatchPathFlag(token, list, ref i, "--open-tasknote", out var notePath))
            {
                if (!string.IsNullOrEmpty(notePath))
                    requests.Add(new AppActivationRequest(AppActivationKind.OpenTaskNote, NormalizePath(notePath, workingDirectory)));
                continue;
            }

            if (TryMatchPathFlag(token, list, ref i, "--open-image", out var imagePath))
            {
                if (!string.IsNullOrEmpty(imagePath))
                    requests.Add(new AppActivationRequest(AppActivationKind.OpenImage, NormalizePath(imagePath, workingDirectory)));
                continue;
            }

            if (TryMatchPathFlag(token, list, ref i, "--open-image-project", out var projectPath))
            {
                if (!string.IsNullOrEmpty(projectPath))
                    requests.Add(new AppActivationRequest(AppActivationKind.OpenImageProject, NormalizePath(projectPath, workingDirectory)));
                continue;
            }

            if (TryMatchPathFlag(token, list, ref i, "--open-karaoke", out var karaokePath))
            {
                if (!string.IsNullOrEmpty(karaokePath))
                    requests.Add(new AppActivationRequest(AppActivationKind.OpenKaraokePackage, NormalizePath(karaokePath, workingDirectory)));
                continue;
            }

            if (token.StartsWith("--", StringComparison.Ordinal))
                continue;

            var normalized = NormalizePath(token, workingDirectory);
            if (!string.IsNullOrEmpty(normalized))
                requests.Add(new AppActivationRequest(ClassifyPath(normalized), normalized));
        }

        if (requests.Count == 0 && !startBackground)
            requests.Add(new AppActivationRequest(AppActivationKind.Default));

        return new AppActivationPlan(startBackground, requests);
    }

    private static bool TryMatchPathFlag(string token, string[] list, ref int index, string flag, out string? value)
    {
        if (token.Equals(flag, StringComparison.OrdinalIgnoreCase))
        {
            if (index + 1 < list.Length)
            {
                value = list[++index];
                return true;
            }

            value = null;
            return true;
        }

        var prefix = flag + "=";
        if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = token[prefix.Length..];
            return true;
        }

        value = null;
        return false;
    }

    private static string NormalizePath(string rawPath, string? workingDirectory)
    {
        var cleaned = rawPath.Trim().Trim('"').Trim();
        if (string.IsNullOrEmpty(cleaned))
            return string.Empty;

        try
        {
            if (!Path.IsPathRooted(cleaned) && !string.IsNullOrWhiteSpace(workingDirectory))
                return Path.GetFullPath(cleaned, workingDirectory);

            return Path.GetFullPath(cleaned);
        }
        catch
        {
            return cleaned;
        }
    }
}

