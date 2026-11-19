using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.RegularExpressions;

namespace MaestriniDev.Windows.Editor.Components;

public sealed class ImageColorPicker : UserControl
{
    private readonly Button _swatch = new() { Width = 34, Height = 30, Content = "+", ToolTip = "Selecionar cor personalizada" };
    private readonly TextBox _hex = new() { MinWidth = 90, Height = 30, Margin = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
    public event Action<string>? ColorSelected;
    public string ColorValue { get; private set; } = "#FFFFFF";

    public ImageColorPicker()
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 8) };
        var apply = new Button { Content = "Aplicar", Padding = new Thickness(6) };
        DockPanel.SetDock(apply, Dock.Right); row.Children.Add(apply);
        DockPanel.SetDock(_swatch, Dock.Left); row.Children.Add(_swatch);
        row.Children.Add(_hex); Content = row;
        SetColor(ColorValue);
        _hex.TextChanged += (_, _) =>
        {
            if (TryColor(_hex.Text, out var color)) { _swatch.Background = new SolidColorBrush(color); _hex.ToolTip = "Cor hexadecimal"; }
            else _hex.ToolTip = "Use #RRGGBB ou #AARRGGBB";
        };
        void Apply()
        {
            if (!TryColor(_hex.Text, out var color)) { _hex.ToolTip = "Cor inválida: use #RRGGBB ou #AARRGGBB"; return; }
            SetColor(color.ToString()); ColorSelected?.Invoke(ColorValue);
        }
        apply.Click += (_, _) => Apply();
        _hex.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { Apply(); e.Handled = true; } };
        _swatch.Click += (_, _) => OpenPicker();
    }

    private static bool TryColor(string text, out Color color)
    {
        color = Colors.White;
        if (text.Equals("transparent", StringComparison.OrdinalIgnoreCase)) { color = Colors.Transparent; return true; }
        if (!Regex.IsMatch(text.Trim(), "^#(?:[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) return false;
        color = (Color)ColorConverter.ConvertFromString(text.Trim()); return true;
    }

    public void SetColor(string value)
    {
        if (!TryColor(value, out var color)) return;
        ColorValue = color.A == 255 ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : color.ToString();
        _hex.Text = ColorValue;
        _swatch.Background = new SolidColorBrush(color);
        _swatch.Foreground = color.R + color.G + color.B > 380 ? Brushes.Black : Brushes.White;
    }

    private void OpenPicker()
    {
        TryColor(_hex.Text, out var current);
        var dialog = new Window { Title = "Selecionar cor", Owner = Window.GetWindow(this), Width = 360, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(20, 36, 59)), Foreground = Brushes.White };
        var panel = new StackPanel { Margin = new Thickness(18) };
        var preview = new Border { Height = 56, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 12) };
        var code = new TextBlock { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(preview); panel.Children.Add(code);
        Slider Channel(string name, byte value)
        {
            panel.Children.Add(new TextBlock { Text = name });
            var slider = new Slider { Minimum = 0, Maximum = 255, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 8) };
            panel.Children.Add(slider); return slider;
        }
        var red = Channel("Vermelho", current.R); var green = Channel("Verde", current.G);
        var blue = Channel("Azul", current.B); var alpha = Channel("Opacidade", current.A);
        Color Value() => Color.FromArgb((byte)alpha.Value, (byte)red.Value, (byte)green.Value, (byte)blue.Value);
        void Preview() { preview.Background = new SolidColorBrush(Value()); code.Text = Value().ToString(); }
        foreach (var slider in new[] { red, green, blue, alpha }) slider.ValueChanged += (_, _) => Preview();
        var apply = new Button { Content = "Usar esta cor", Padding = new Thickness(8) };
        apply.Click += (_, _) => { SetColor(Value().ToString()); ColorSelected?.Invoke(ColorValue); dialog.Close(); };
        panel.Children.Add(apply); Preview(); dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; dialog.ShowDialog();
    }
}
