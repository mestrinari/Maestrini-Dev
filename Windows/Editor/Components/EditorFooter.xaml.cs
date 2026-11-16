using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorFooter : EditorControl
{
    public EditorFooter() => InitializeComponent();
    public Button UndoButtonControl => UndoButton;
    public Button RedoButtonControl => RedoButton;
    public TextBlock ZoomTextControl => ZoomText;
    public TextBlock StatusTextControl => StatusText;
}
