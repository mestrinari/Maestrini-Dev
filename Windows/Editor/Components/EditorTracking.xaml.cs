using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorTracking : EditorControl
{
    public EditorTracking() => InitializeComponent();
    public CheckBox PreviewOverlayControl => PreviewOverlay;
}
