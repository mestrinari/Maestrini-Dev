using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorBorderProperties : EditorControl
{
    public EditorBorderProperties() => InitializeComponent();
    public TextBox ColorInputControl => ColorInput;
    public Slider StrokeSliderControl => StrokeSlider;
    public Slider BorderOpacitySliderControl => BorderOpacitySlider;
}
