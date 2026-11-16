using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorAppearance : EditorControl
{
    public EditorAppearance() => InitializeComponent();
    public TextBlock PropertyTargetControl => PropertyTarget;
    public WrapPanel PaletteControl => Palette;
    public Slider ObjectOpacitySliderControl => ObjectOpacitySlider;
}
