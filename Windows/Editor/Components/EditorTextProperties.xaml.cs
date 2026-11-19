using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorTextProperties : EditorControl
{
    public EditorTextProperties() => InitializeComponent();
    public TextBox TextEditorInputControl => TextEditorInput;
    public TextBox TextColorInputControl => TextColorInput;
    public Slider FontSliderControl => FontSlider;
    public CheckBox BoldInputControl => BoldInput;
    private void TextColorInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TextColorSwatch != null) UpdateColorSwatch(TextColorSwatch, TextColorInput.Text);
    }
}
