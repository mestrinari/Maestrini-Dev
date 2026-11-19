using System.Text.Json.Serialization;

namespace MaestriniDev.Windows;

internal sealed class ImageItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "Rectangle";
    public string? StepId { get; set; }
    public string? Asset { get; set; }
    public string Name { get; set; } = "Imagem";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double Rotation { get; set; }
    public string Color { get; set; } = "#0EA5E9";
    public string Fill { get; set; } = "transparent";
    public double Opacity { get; set; } = .15;
    public double ObjectOpacity { get; set; } = 1;
    public double BorderOpacity { get; set; } = 1;
    public string? TextColor { get; set; }
    public double StrokeWidth { get; set; } = 3;
    public string FontFamily { get; set; } = "Segoe UI";
    public double EraserDensity { get; set; } = 1;
    public bool LineReverse { get; set; }
    public double FontSize { get; set; } = 36;
    public bool Bold { get; set; } = true;
    public bool Locked { get; set; } = false;
    public string Text { get; set; } = "";
    public List<ImagePoint> Points { get; set; } = [];
    [JsonIgnore] public string Label => $"{(Locked ? "🔒 " : "")}{(Kind switch { "Image" => Name, "Text" => Text.Replace('\n', ' '), "Pen" => "Traço", "Eraser" => "Borracha", "Line" => "Linha", "Circle" => "Círculo", "Triangle" => "Triângulo", _ => "Retângulo" })}";
    public ImageItem Clone() { var copy = (ImageItem)MemberwiseClone(); copy.Points = [.. Points]; return copy; }
}
