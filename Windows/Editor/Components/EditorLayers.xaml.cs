using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorLayers : EditorControl
{
    public EditorLayers() => InitializeComponent();
    public ListBox ItemsListControl => ItemsList;
    public ComboBox ItemStepControl => ItemStep;
}
