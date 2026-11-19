using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorFillProperties : EditorControl
{
    public EditorFillProperties() => InitializeComponent();
    public TextBox FillInputControl => FillInput;
    public Slider OpacitySliderControl => OpacitySlider;
    private void FillInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (FillSwatch != null) UpdateColorSwatch(FillSwatch, FillInput.Text);
    }
}
