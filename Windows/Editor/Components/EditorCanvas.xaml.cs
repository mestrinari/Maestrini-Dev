using System.Windows.Controls;
using System.Windows.Media;

namespace MaestriniDev.Windows.Editor.Components;

public partial class EditorCanvas : EditorControl
{
    public EditorCanvas() => InitializeComponent();
    public ScrollViewer ViewportControl => Viewport;
    public Grid SurfaceControl => Surface;
    public ScaleTransform ZoomTransformControl => ZoomTransform;
    public Image PreviewImageControl => PreviewImage;
    public Canvas AdornersControl => Adorners;
    public Border EmptyHintControl => EmptyHint;
    public StackPanel CropActionsControl => CropActions;
}
