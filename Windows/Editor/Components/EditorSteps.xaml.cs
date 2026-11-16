using System.Windows.Controls;
namespace MaestriniDev.Windows.Editor.Components;
public partial class EditorSteps : EditorControl
{
    public EditorSteps() => InitializeComponent();
    public TextBox StepCodeControl => StepCode;
    public TextBox StepNameControl => StepName;
    public TextBox StepColorControl => StepColor;
    public TextBox StepDescriptionControl => StepDescription;
    public CheckBox IncludeOverlayControl => IncludeOverlay;
    public ListBox StepsListControl => StepsList;
}
