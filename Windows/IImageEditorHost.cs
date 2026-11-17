using System.Threading.Tasks;

namespace MaestriniDev.Windows;

public interface IImageEditorHost
{
    void SelectTool(string tool);
    void ExecuteAction(string action);
    Task TriggerCapture();
    void SetStrokeWidth(double width);
    void SetFillOpacity(double opacity);
    void SetItemText(string text);
    void SetPrimaryColor(string hex);
    void SetFillColor(string hex);
    void SetTextColor(string hex);
    void SetFontSize(double size);
    void ToggleBold();
    void ToggleLockSelected();
}

