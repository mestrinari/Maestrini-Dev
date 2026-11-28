using System.Text.Json.Serialization;

namespace MaestriniDev.Models;

public sealed class PetManifest
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("displayName")]
    public string DisplayName { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("spriteVersionNumber")]
    public int SpriteVersionNumber { get; set; } = 1;

    [JsonPropertyName("spritesheetPath")]
    public string SpritesheetPath { get; set; } = "spritesheet.webp";
}

public sealed record PetDefinition(
    string Id,
    string DisplayName,
    string Description,
    string SpritesheetFullPath
);

public sealed class PetPreferences
{
    public string? SelectedPetId { get; set; }
    public bool Topmost { get; set; } = true;
    public bool PositionLocked { get; set; }
    public bool AutonomousWalk { get; set; } = true;
    public double Scale { get; set; } = 0.85;
    public double Opacity { get; set; } = 1.0;
    public double? Left { get; set; }
    public double? Top { get; set; }
}

