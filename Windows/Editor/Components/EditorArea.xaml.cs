using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorArea : EditorControl
{
    public EditorArea() => InitializeComponent();
    public TextBox CanvasWControl => CanvasW;
    public TextBox CanvasHControl => CanvasH;
}
