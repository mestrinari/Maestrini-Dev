using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;
using MaestriniDev.Services;

namespace Maestrini_Dev;

public partial class MainWindow : Window, ICubeHost
{
    private readonly Dictionary<string, Window> _modules = new();
    private readonly CubeController _cubeController;

    public Window Window => this;
    public FrameworkElement InteractionSurface => CubeInteractionSurface;
    Viewport3D ICubeHost.Viewport => Viewport;
    ModelVisual3D ICubeHost.CubeRoot => CubeRoot;
    AxisAngleRotation3D ICubeHost.RotationX3D => RotationX3D;
    AxisAngleRotation3D ICubeHost.RotationY3D => RotationY3D;
    AxisAngleRotation3D ICubeHost.RotationZ3D => RotationZ3D;
    ScaleTransform3D ICubeHost.PanelScale3D => PanelScale3D;
    TranslateTransform3D ICubeHost.PanelTranslate3D => PanelTranslate3D;
    TextBlock? ICubeHost.StatusText => StatusText;
    TextBlock? ICubeHost.TransformText => TransformText;

    public MainWindow()
    {
        InitializeComponent();
        _cubeController = new CubeController(this, initialMode: "rotate");
    }

    private void Module_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string module })
            return;

        var windowType = module switch
        {
            "http-client" => "ApiWindow",
            "workflows" => "WorkflowsWindow",
            "collections" => "ConsoleWindow",
            "console" => "ConsoleWindow",
            "page-1" => "Page1Window",
            "page-2" => "Page2Window",
            "floating-canvas" => "FloatingCanvasWindow",
            _ => null
        };

        if (windowType is null)
            return;

        if (_modules.TryGetValue(module, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;

            existing.Activate();
            return;
        }

        var type = Assembly.GetExecutingAssembly().GetTypes()
            .FirstOrDefault(candidate =>
                typeof(Window).IsAssignableFrom(candidate) &&
                candidate.Name.Equals(windowType, StringComparison.Ordinal));

        if (type is null)
        {
            StatusText.Text = $"Janela {windowType} ainda não encontrada.";
            return;
        }

        if (Activator.CreateInstance(type) is not Window window)
        {
            StatusText.Text = $"Não foi possível abrir {windowType}.";
            return;
        }

        _modules[module] = window;
        window.Closed += (_, _) => _modules.Remove(module);
        window.Show();
        window.Activate();
    }
}
