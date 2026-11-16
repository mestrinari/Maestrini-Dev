using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorTransform : EditorControl
{
    public EditorTransform() => InitializeComponent();
    public TextBox RotationInputControl => RotationInput;
}
