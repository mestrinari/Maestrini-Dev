using System.Text.Json.Serialization;

namespace MaestriniDev.Windows;

internal sealed class ImageDocument
{
    public int Version { get; set; } = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Revision { get; set; } = Guid.NewGuid().ToString("N");
    public int Width { get; set; } = 1200;
    public int Height { get; set; } = 800;
    public string? BaseAsset { get; set; }
    public bool IncludeOverlay { get; set; } = true;
    public List<ImageItem> Items { get; set; } = [];
    public List<ImageStep> Steps { get; set; } = [];
    [JsonIgnore] public Dictionary<string, byte[]> Assets { get; set; } = [];

    public ILookup<string, ImageItem> TrackedItemsByStep() =>
        Items.Where(item => item.StepId != null && item.Kind != "Eraser")
            .ToLookup(item => item.StepId!, StringComparer.Ordinal);

    public ImageDocument Clone() => new() { Version = Version, Id = Id, Revision = Revision, Width = Width, Height = Height, BaseAsset = BaseAsset, IncludeOverlay = IncludeOverlay, Items = Items.Select(i => i.Clone()).ToList(), Steps = Steps.Select(s => s.Clone()).ToList(), Assets = new(Assets) };
}
