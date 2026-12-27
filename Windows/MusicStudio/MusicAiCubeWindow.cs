using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.MusicStudio;

public sealed class MusicAiCubeWindow : Window, ICubeHost
{
    private readonly MusicStudioWorkspace _workspace;
    private readonly CubeController _cube;
    private readonly Viewport3D _viewport = new();
    private readonly ModelVisual3D _cubeRoot = new();
    private readonly Grid _surface = new();
    private readonly AxisAngleRotation3D _rx = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _ry = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _rz = new(new Vector3D(0, 0, 1), 0);
    private readonly ScaleTransform3D _scale = new(1.08, 1.08, 1.08);
    private readonly TranslateTransform3D _translation = new();

    private readonly Dictionary<Button, MusicStudioModule> _moduleButtons = [];
    private readonly TextBlock _activeAudioText = new()
    {
        Foreground = Brush("#C9DEF0"),
        FontSize = 11,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    private TaskCompletionSource<bool>? _deferredClose;
    private bool _closingConfirmed;
    private bool _isClosed;

    Window ICubeHost.Window => this;
    FrameworkElement ICubeHost.InteractionSurface => _surface;
    Viewport3D ICubeHost.Viewport => _viewport;
    ModelVisual3D ICubeHost.CubeRoot => _cubeRoot;
    AxisAngleRotation3D ICubeHost.RotationX3D => _rx;
    AxisAngleRotation3D ICubeHost.RotationY3D => _ry;
    AxisAngleRotation3D ICubeHost.RotationZ3D => _rz;
    ScaleTransform3D ICubeHost.PanelScale3D => _scale;
    TranslateTransform3D ICubeHost.PanelTranslate3D => _translation;
    TextBlock? ICubeHost.StatusText => null;
    TextBlock? ICubeHost.TransformText => null;

    public MusicAiCubeWindow()
    {
        Title = "Cubo 3D · IA de Música";
        Width = 460;
        Height = 460;
        MinWidth = 340;
        MinHeight = 340;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;

        _workspace = new MusicStudioWorkspace(this);
        _workspace.WorkspaceStateChanged += OnWorkspaceStateChanged;

        _surface.Background = Brushes.Transparent;
        Content = _surface;

        _viewport.ClipToBounds = false;
        _viewport.Camera = new PerspectiveCamera(new Point3D(0, 0, 5.4), new Vector3D(0, 0, -5.4), new Vector3D(0, 1, 0), 31);
        _surface.Children.Add(_viewport);

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Colors.White));
        lights.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-0.3, -0.6, -1)));
        _viewport.Children.Add(new ModelVisual3D { Content = lights });

        var transforms = new Transform3DGroup();
        transforms.Children.Add(_scale);
        transforms.Children.Add(new RotateTransform3D(_rx));
        transforms.Children.Add(new RotateTransform3D(_ry));
        transforms.Children.Add(new RotateTransform3D(_rz));
        transforms.Children.Add(_translation);
        _cubeRoot.Transform = transforms;
        _viewport.Children.Add(_cubeRoot);

        BuildFaces();
        RefreshCubeHighlights();

        _cube = new CubeController(this);
        _cube.BuildContextMenu(ExtendContextMenu);

        Closed += (_, _) =>
        {
            _isClosed = true;
            _workspace.WorkspaceStateChanged -= OnWorkspaceStateChanged;
            _cube.DetachEvents();
            _deferredClose?.TrySetResult(true);
        };
    }

    private void OnWorkspaceStateChanged(object? sender, EventArgs e)
    {
        if (_isClosed)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            if (!_isClosed)
                RefreshCubeHighlights();
        });
    }

    private void RefreshCubeHighlights()
    {
        var audioName = _workspace.Host.StudioActiveAudioName;
        _activeAudioText.Text = $"♪ {audioName}";
        _activeAudioText.ToolTip = audioName;

        foreach (var (button, module) in _moduleButtons)
        {
            var isOpen = _workspace.IsModuleVisible(module);
            button.Background = isOpen ? Brush("#1D4A6E") : Brush("#233B56");
            button.BorderBrush = isOpen ? Brush("#6ED8FF") : Brush("#436B90");
        }
    }

    private void BuildFaces()
    {
        var audioBar = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 1, 0, 4) };
        var openWavButton = new Button
        {
            Content = "Abrir",
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Background = Brush("#1D4A6E"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#62C9FF"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = "Abrir WAV para o estúdio"
        };
        openWavButton.Click += (_, _) => _workspace.Host.StudioOpenWav();
        DockPanel.SetDock(openWavButton, Dock.Right);
        audioBar.Children.Add(openWavButton);
        audioBar.Children.Add(_activeAudioText);

        AddFace("ESTÚDIO",
            [
                ("Entrada & Áudio", "module:SessionInput"),
                ("Afinador (Ao Vivo)", "module:Tuner"),
                ("Acordes & Harmonia", "module:Harmony"),
                ("Ritmo & Estudo", "module:Rhythm"),
                ("Transcrição & PDF", "module:Transcription"),
                ("Janela Completa", "action:full-window")
            ],
            0, 0, 0, 0, 0.86, audioBar);

        AddFace("ANÁLISE",
            [
                ("Estrutura (Seções)", "module:Structure"),
                ("Stems (Demucs)", "module:Stems"),
                ("Mesa de Stems", "action:stem-mixer"),
                ("Karaokê Panda", "action:karaoke"),
                ("MusicXML", "module:MusicXml"),
                ("Relatório JSON", "action:export-report"),
                ("Converter Mídia", "action:converter")
            ],
            0, 90, 0.86, 0, 0);

        AddFace("IA & RAG",
            [
                ("Tutor Panda (Voz)", "module:TutorRag"),
                ("Base RAG (Catálogo)", "action:knowledge-base"),
                ("Laboratório IA", "module:AiLab"),
                ("Fusão de Runs", "module:AiLab"),
                ("Perfis de IA", "module:SessionInput"),
                ("Entrada & Áudio", "module:SessionInput")
            ],
            0, 180, 0, 0, -0.86);

        AddFace("CONTROLE",
            [
                ("Gravar / Parar", "action:record"),
                ("Analisar Agora", "action:analyze"),
                ("Afinador Ao Vivo", "action:live-tuner"),
                ("Ouvir / Pausar Cliques", "action:beat-guide"),
                ("Repetir Trecho", "action:beat-loop"),
                ("Parar Áudio / Voz", "action:stop-audio")
            ],
            0, -90, -0.86, 0, 0);

        AddFace("PIPS",
            [
                ("Todos em PiP", "pip:all-on"),
                ("Restaurar Todos", "pip:all-off"),
                ("Organizar Grade", "pip:arrange"),
                ("Kit Violão (3 PiPs)", "kit:guitar"),
                ("Kit Partitura (3 PiPs)", "kit:score"),
                ("Ocultar Módulos", "pip:hide-all")
            ],
            -90, 0, 0, 0.86, 0);

        AddFace("EXPORTAR",
            [
                ("Exportar PDF", "action:export-pdf"),
                ("Exportar MusicXML", "action:export-xml"),
                ("Exportar JSON", "action:export-json"),
                ("Guia de Cliques", "action:export-clicks"),
                ("Verificar Motores", "action:health"),
                ("Fechar Estúdio", "action:close")
            ],
            90, 0, 0, -0.86, 0);
    }

    private void AddFace(
        string title,
        (string Label, string Action)[] buttons,
        double angleX,
        double angleY,
        double offsetX,
        double offsetY,
        double offsetZ,
        UIElement? headerExtra = null)
    {
        const double half = 0.86;
        var face = new Viewport2DVisual3D
        {
            Geometry = new MeshGeometry3D
            {
                Positions = new Point3DCollection { new(-half, -half, 0), new(half, -half, 0), new(half, half, 0), new(-half, half, 0) },
                TextureCoordinates = new PointCollection { new(0, 1), new(1, 1), new(1, 0), new(0, 0) },
                TriangleIndices = new Int32Collection { 0, 1, 2, 0, 2, 3 }
            },
            Material = new DiffuseMaterial(Brushes.White)
        };
        Viewport2DVisual3D.SetIsVisualHostMaterial(face.Material, true);

        var transform = new Transform3DGroup();
        transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), angleX)));
        transform.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), angleY)));
        transform.Children.Add(new TranslateTransform3D(offsetX, offsetY, offsetZ));
        face.Transform = transform;

        var border = new Border
        {
            Width = 250,
            Height = 250,
            Background = Brush("#14243B"),
            BorderBrush = Brush("#62C9FF"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(10)
        };

        var layout = new Grid();
        var hasExtra = headerExtra is not null;
        layout.RowDefinitions.Add(new RowDefinition { Height = hasExtra ? GridLength.Auto : new GridLength(32) });
        if (hasExtra)
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var heading = new TextBlock
        {
            Text = title,
            Foreground = Brush("#6ED8FF"),
            FontSize = hasExtra ? 15 : 17,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = hasExtra ? new Thickness(0, 0, 0, 2) : new Thickness(0)
        };
        layout.Children.Add(heading);

        if (headerExtra is not null)
        {
            Grid.SetRow(headerExtra, 1);
            layout.Children.Add(headerExtra);
        }

        var grid = new UniformGrid { Columns = 2, Rows = (buttons.Length + 1) / 2 };
        Grid.SetRow(grid, hasExtra ? 2 : 1);

        foreach (var (label, action) in buttons)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                ToolTip = label,
                Tag = action,
                Margin = new Thickness(hasExtra ? 2.5 : 3),
                FontSize = hasExtra ? 12 : 12.5,
                FontWeight = FontWeights.SemiBold,
                Background = Brush("#233B56"),
                Foreground = Brushes.White,
                BorderBrush = Brush("#436B90"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };

            if (action.StartsWith("module:", StringComparison.Ordinal) &&
                Enum.TryParse<MusicStudioModule>(action[7..], out var module))
            {
                _moduleButtons[button] = module;
            }

            button.Click += (_, _) => InvokeAction(action);
            grid.Children.Add(button);
        }

        layout.Children.Add(grid);
        border.Child = layout;
        face.Visual = border;
        _cubeRoot.Children.Add(face);
    }

    private void InvokeAction(string action)
    {
        if (action.StartsWith("module:", StringComparison.Ordinal) &&
            Enum.TryParse<MusicStudioModule>(action[7..], out var module))
        {
            _workspace.OpenOrFocus(module);
            return;
        }

        switch (action)
        {
            case "action:full-window":
                MusicStudioWorkspace.OpenFullClassicWindow();
                break;
            case "action:stem-mixer":
                _workspace.Host.StudioOpenStemMixer();
                break;
            case "action:karaoke":
                KaraokeWindow.OpenOrFocus();
                break;
            case "action:export-report":
                _workspace.Host.StudioExportAnalysisReport();
                break;
            case "action:converter":
                _workspace.Host.StudioOpenConverter();
                break;
            case "action:knowledge-base":
                _workspace.Host.StudioOpenKnowledgeBase();
                break;
            case "action:record":
                _workspace.Host.StudioToggleRecord();
                break;
            case "action:analyze":
                _workspace.Host.StudioAnalyze();
                break;
            case "action:live-tuner":
                _workspace.Host.StudioToggleLiveTuner();
                break;
            case "action:beat-guide":
                _workspace.Host.StudioToggleBeatGuide();
                break;
            case "action:beat-loop":
                _workspace.Host.StudioToggleBeatLoop();
                break;
            case "action:stop-audio":
                _workspace.Host.StudioStopAllAudio();
                break;
            case "pip:all-on":
                _workspace.SetAllVisibleModulesPip(true);
                break;
            case "pip:all-off":
                _workspace.SetAllVisibleModulesPip(false);
                break;
            case "pip:arrange":
                _workspace.ArrangeVisibleGrid();
                break;
            case "kit:guitar":
                _workspace.OpenPresetKit(MusicStudioModule.Tuner, MusicStudioModule.Rhythm, MusicStudioModule.Structure);
                break;
            case "kit:score":
                _workspace.OpenPresetKit(MusicStudioModule.Transcription, MusicStudioModule.MusicXml, MusicStudioModule.Rhythm);
                break;
            case "pip:hide-all":
                _workspace.HideAllModules();
                break;
            case "action:export-pdf":
                _workspace.Host.StudioExportPdf();
                break;
            case "action:export-xml":
                _workspace.Host.StudioExportMusicXml();
                break;
            case "action:export-json":
                _workspace.Host.StudioExportJson();
                break;
            case "action:export-clicks":
                _workspace.Host.StudioExportBeatGuide();
                break;
            case "action:health":
                _workspace.Host.StudioCheckEngines();
                break;
            case "action:close":
                Close();
                break;
        }
    }

    private void ExtendContextMenu(ContextMenu menu)
    {
        var modulesMenu = new MenuItem { Header = "Módulos PiP da IA de Música" };
        modulesMenu.SubmenuOpened += (_, _) =>
        {
            foreach (var item in modulesMenu.Items)
            {
                if (item is MenuItem { Tag: MusicStudioModule module } menuItem)
                    menuItem.IsChecked = _workspace.IsModuleVisible(module);
            }
        };

        foreach (var descriptor in MusicStudioModules.All)
        {
            var target = descriptor.Module;
            var item = new MenuItem
            {
                Header = descriptor.ShortLabel,
                Tag = target,
                IsCheckable = true,
                IsChecked = _workspace.IsModuleVisible(target)
            };
            item.Click += (_, _) => _workspace.OpenOrFocus(target);
            modulesMenu.Items.Add(item);
        }

        var pipAllOn = new MenuItem { Header = "Todos os módulos em PiP" };
        pipAllOn.Click += (_, _) => _workspace.SetAllVisibleModulesPip(true);

        var pipAllOff = new MenuItem { Header = "Restaurar módulos" };
        pipAllOff.Click += (_, _) => _workspace.SetAllVisibleModulesPip(false);

        var arrange = new MenuItem { Header = "Organizar módulos em grade" };
        arrange.Click += (_, _) => _workspace.ArrangeVisibleGrid();

        var hideAll = new MenuItem { Header = "Ocultar todos os módulos" };
        hideAll.Click += (_, _) => _workspace.HideAllModules();

        var openFull = new MenuItem { Header = "Abrir Janela Completa (Tutor de Violão)" };
        openFull.Click += (_, _) => MusicStudioWorkspace.OpenFullClassicWindow();
        var karaoke = new MenuItem { Header = "Abrir Karaokê Panda" };
        karaoke.Click += (_, _) => KaraokeWindow.OpenOrFocus();

        menu.Items.Insert(0, modulesMenu);
        menu.Items.Insert(1, pipAllOn);
        menu.Items.Insert(2, pipAllOff);
        menu.Items.Insert(3, arrange);
        menu.Items.Insert(4, hideAll);
        menu.Items.Insert(5, openFull);
        menu.Items.Insert(6, karaoke);
        menu.Items.Insert(6, new Separator());
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closingConfirmed)
            return;

        e.Cancel = true;
        if (_deferredClose is not null)
            return;

        _deferredClose = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.BeginInvoke(ShutdownAndCloseAsync);
    }

    internal Task<bool> RequestCloseAsync()
    {
        if (!_isClosed && _deferredClose is null)
            Close();

        return _deferredClose?.Task ?? Task.FromResult(_isClosed);
    }

    private async void ShutdownAndCloseAsync()
    {
        try
        {
            await _workspace.ShutdownAsync();
            _closingConfirmed = true;
            if (!_isClosed)
                Close();
        }
        finally
        {
            if (_isClosed)
                _deferredClose?.TrySetResult(true);
        }
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}

