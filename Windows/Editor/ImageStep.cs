using System.Text.Json.Serialization;

namespace MaestriniDev.Windows;

internal sealed class ImageStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = "#0EA5E9";
    [JsonIgnore] public string Label => $"{Code} · {Name}";
    public ImageStep Clone() => (ImageStep)MemberwiseClone();
}
