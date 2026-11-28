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
    private readonly List<MaestriniDev.Windows.MacroConfiguravelWindow> _macroWindows = new();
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
    private TextBlock? ModuleStatusText => FindName("StatusText") as TextBlock;
    TextBlock? ICubeHost.StatusText => ModuleStatusText;
    TextBlock? ICubeHost.TransformText => FindName("TransformText") as TextBlock;

    private void ReportModuleError(string message)
    {
        if (ModuleStatusText is { } status)
            status.Text = message;
        else
            MessageBox.Show(this, message, "Maestrini Dev", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public MainWindow()
    {
        InitializeComponent();
        _cubeController = new CubeController(this, initialMode: "move");
        _cubeController.BuildContextMenu(AdicionarOpcoesMenuPrincipal);
    }

    private void AdicionarOpcoesMenuPrincipal(ContextMenu menu)
    {
        var itemCacheModal = new MenuItem { Header = "📋 Caches Rápidos (Colar / Botões)" };
        itemCacheModal.Click += (_, _) => AbrirClipboardCacheModal();

        var itemCacheSaves = new MenuItem { Header = "💾 Gerenciar Cache & Saves" };
        itemCacheSaves.Click += (_, _) => AbrirClipboardCacheGerenciador();

        var itemNovoMacro = new MenuItem { Header = "⌨ Novo Botão Macro" };
        itemNovoMacro.Click += (_, _) => CriarNovoBotaoMacro();

        menu.Items.Insert(0, new Separator());
        menu.Items.Insert(0, itemNovoMacro);
        menu.Items.Insert(0, itemCacheSaves);
        menu.Items.Insert(0, itemCacheModal);
    }

    private static void AbrirClipboardCacheModal()
    {
        var existente = Application.Current.Windows
            .OfType<MaestriniDev.Windows.ClipboardCacheModalWindow>()
            .FirstOrDefault();

        if (existente is not null)
        {
            if (existente.WindowState == WindowState.Minimized)
                existente.WindowState = WindowState.Normal;
            existente.Topmost = true;
            return;
        }

        var janela = new MaestriniDev.Windows.ClipboardCacheModalWindow();
        janela.Show();
    }

    private static void AbrirClipboardCacheGerenciador()
    {
        var existente = Application.Current.Windows
            .OfType<MaestriniDev.Windows.ClipboardCacheWindow>()
            .FirstOrDefault();

        if (existente is not null)
        {
            if (existente.WindowState == WindowState.Minimized)
                existente.WindowState = WindowState.Normal;
            existente.Activate();
            return;
        }

        var janela = new MaestriniDev.Windows.ClipboardCacheWindow();
        janela.Show();
        janela.Activate();
    }


    private void Module_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string module })
            return;

        if (module == "macro-config")
        {
            CriarNovoBotaoMacro();
            return;
        }

        var windowType = module switch
        {
            "collections" => "ConsoleWindow",
            "http-client" => "ApiWindow",
            "workflows" => "WorkflowsWindow",
            "console" => "ConsoleWindow",
            "page-1" => "Page1Window",
            "page-2" => "MacroWindow",
            "macro-config" => "MacroConfiguravelWindow",
            "clipboard-cache" => "ClipboardCacheWindow",
            "clipboard-modal" => "ClipboardCacheModalWindow",
            "floating-canvas" => "FloatingCanvasWindow",
            _ => null
        };

        if (windowType is null)
            return;

        if (_modules.TryGetValue(module, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;

            if (existing is not MaestriniDev.Windows.MacroWindow &&
                existing is not MaestriniDev.Windows.ColarWindow &&
                existing is not MaestriniDev.Windows.MacroConfiguravelWindow)
                existing.Activate();

            return;
        }

        var type = Assembly.GetExecutingAssembly().GetTypes()
            .FirstOrDefault(candidate =>
                typeof(Window).IsAssignableFrom(candidate) &&
                candidate.Name.Equals(windowType, StringComparison.Ordinal));

        if (type is null)
        {
            ReportModuleError($"Janela {windowType} ainda não encontrada.");
            return;
        }

        if (Activator.CreateInstance(type) is not Window window)
        {
            ReportModuleError($"Não foi possível abrir {windowType}.");
            return;
        }

        _modules[module] = window;

        window.Closed += (_, _) => _modules.Remove(module);

        window.Show();

        if (window is not MaestriniDev.Windows.MacroWindow &&
            window is not MaestriniDev.Windows.ColarWindow &&
            window is not MaestriniDev.Windows.MacroConfiguravelWindow)
            window.Activate();
    }

    private void CriarNovoBotaoMacro()
    {
        var sugestao = new MacroTecladoConfig
        {
            NomeBotao = $"Macro {_macroWindows.Count + 1}"
        };

        var modal = new MaestriniDev.Windows.MacroConfigModalWindow(sugestao);
        if (modal.ShowDialog() != true)
            return;

        var config = modal.ResultadoConfig;
        MacroTecladoConfig.SalvarNoRepositorio(config);

        var macroWindow = new MaestriniDev.Windows.MacroConfiguravelWindow(config);
        var indice = _macroWindows.Count;
        var area = SystemParameters.WorkArea;
        var coluna = indice % 4;
        var linha = indice / 4;

        macroWindow.WindowStartupLocation = WindowStartupLocation.Manual;
        macroWindow.Left = area.Left + (area.Width - macroWindow.Width) / 2 + (coluna * 124) - 180;
        macroWindow.Top = area.Top + (area.Height - macroWindow.Height) / 2 + (linha * 66);

        _macroWindows.Add(macroWindow);
        macroWindow.Closed += (_, _) => _macroWindows.Remove(macroWindow);
        macroWindow.Show();
    }

}
