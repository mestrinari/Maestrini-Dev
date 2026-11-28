using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MaestriniDev.Models;

namespace MaestriniDev.Services;

public static class PetCatalogService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private static string PreferencesPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev",
        "pet-preferences.json");

    public static IReadOnlyList<PetDefinition> DiscoverPets()
    {
        var collectionDir = ResolveCollectionDirectory();
        if (collectionDir is null || !Directory.Exists(collectionDir))
            return [];

        var pets = new List<PetDefinition>();

        foreach (var petDir in Directory.GetDirectories(collectionDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var manifestPath = Path.Combine(petDir, "pet.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                var json = File.ReadAllText(manifestPath);
                var manifest = JsonSerializer.Deserialize<PetManifest>(json, JsonOptions);
                if (manifest is null || string.IsNullOrWhiteSpace(manifest.Id))
                    continue;

                var spriteFile = Path.Combine(petDir, string.IsNullOrWhiteSpace(manifest.SpritesheetPath)
                    ? "spritesheet.webp"
                    : manifest.SpritesheetPath);

                if (!File.Exists(spriteFile))
                    continue;

                var displayName = string.IsNullOrWhiteSpace(manifest.DisplayName)
                    ? manifest.Id
                    : manifest.DisplayName;

                pets.Add(new PetDefinition(
                    manifest.Id,
                    displayName,
                    manifest.Description ?? string.Empty,
                    spriteFile));
            }
            catch
            {
                // Ignora pastas com manifesto inválido
            }
        }

        return pets;
    }

    public static PetPreferences LoadPreferences()
    {
        try
        {
            if (File.Exists(PreferencesPath))
            {
                var json = File.ReadAllText(PreferencesPath);
                var prefs = JsonSerializer.Deserialize<PetPreferences>(json, JsonOptions);
                if (prefs is not null)
                {
                    prefs.Scale = Math.Clamp(prefs.Scale, 0.4, 2.0);
                    prefs.Opacity = Math.Clamp(prefs.Opacity, 0.3, 1.0);
                    return prefs;
                }
            }
        }
        catch
        {
            // Fallback para padrões
        }

        return new PetPreferences();
    }

    public static void SavePreferences(PetPreferences preferences)
    {
        try
        {
            var dir = Path.GetDirectoryName(PreferencesPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(preferences, JsonOptions);
            File.WriteAllText(PreferencesPath, json);
        }
        catch
        {
            // Evita falha fatal ao persistir preferências
        }
    }

    private static string? ResolveCollectionDirectory()
    {
        var relativeCandidates = new[]
        {
            Path.Combine("assets", "Panda", "colecao-metal-panda"),
            Path.Combine("assets", "Panda")
        };

        var searchRoots = new List<string> { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 6 && current?.Parent is not null; i++)
        {
            current = current.Parent;
            searchRoots.Add(current.FullName);
        }

        foreach (var root in searchRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var rel in relativeCandidates)
            {
                var full = Path.Combine(root, rel);
                if (Directory.Exists(full) && Directory.GetFiles(full, "pet.json", SearchOption.AllDirectories).Length > 0)
                    return full;
            }
        }

        return null;
    }
}

