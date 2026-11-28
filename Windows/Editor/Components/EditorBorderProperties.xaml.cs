using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorBorderProperties : EditorControl
{
    public EditorBorderProperties() => InitializeComponent();
    public TextBox ColorInputControl => ColorInput;
    public Slider StrokeSliderControl => StrokeSlider;
    public Slider BorderOpacitySliderControl => BorderOpacitySlider;
    private void ColorInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ColorSwatch != null) UpdateColorSwatch(ColorSwatch, ColorInput.Text);
    }
}
