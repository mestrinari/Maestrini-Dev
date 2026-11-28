using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorSidebar : EditorControl
{
    public EditorSidebar() => InitializeComponent();
    public StackPanel PropertiesPanelsControl => PropertiesPanels;
    public EditorArea AreaControl => AreaSection;
    public EditorLayers LayersControl => LayersSection;
    public EditorAppearance AppearanceControl => AppearanceSection;
    public EditorBorderProperties BorderControl => BorderSection;
    public EditorFillProperties FillControl => FillSection;
    public EditorTextProperties TextControl => TextSection;
    public EditorTransform TransformControl => TransformSection;
    public EditorTracking TrackingControl => TrackingSection;
}
