using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Windows.VoiceStudio;

public sealed class PetVoiceCubeWindow : Window, ICubeHost
{
    private readonly PetVoiceStudioWorkspace _workspace;
    private readonly CubeController _cube;
    private readonly Viewport3D _viewport = new();
    private readonly ModelVisual3D _cubeRoot = new();
    private readonly Grid _surface = new();
    private readonly AxisAngleRotation3D _rx = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _ry = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _rz = new(new Vector3D(0, 0, 1), 0);
    private readonly ScaleTransform3D _scale = new(1.08, 1.08, 1.08);
    private readonly TranslateTransform3D _translation = new();

    private readonly Dictionary<Button, PetVoiceStudioModule> _moduleButtons = [];
    private readonly List<TextBlock> _activeVoiceTexts = [];
    private readonly List<StackPanel> _recordColumns = [];
    private readonly List<Button> _stopFlowButtons = [];
    private readonly List<Button> _recordButtons = [];
    private readonly List<Button> _pauseButtons = [];
    private readonly List<Button> _abortButtons = [];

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

    public PetVoiceCubeWindow()
    {
        Title = "Cubo 3D · IA de Voz do Pet";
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

        _workspace = new PetVoiceStudioWorkspace(this);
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
        var headerText = _workspace.Host.StudioFrontHeaderText;
        var isRecording = _workspace.Host.StudioIsRecording;
        var isPaused = _workspace.Host.StudioIsRecordingPaused;
        var isAiRunning = _workspace.Host.StudioIsAiRunning;
        var isBusy = _workspace.Host.StudioIsBusy;

        var headerForeground = isPaused
            ? Brush("#FCD34D")
            : isRecording
                ? Brush("#FCA5A5")
                : isBusy || isAiRunning
                    ? Brush("#93C5FD")
                    : Brush("#C9DEF0");

        foreach (var activeVoiceText in _activeVoiceTexts)
        {
            activeVoiceText.Text = headerText;
            activeVoiceText.Foreground = headerForeground;
            activeVoiceText.ToolTip = headerText;
        }

        var showStopFlow = isAiRunning && !isRecording;
        foreach (var recordColumn in _recordColumns)
            recordColumn.Visibility = showStopFlow ? Visibility.Collapsed : Visibility.Visible;
        foreach (var stopFlowButton in _stopFlowButtons)
            stopFlowButton.Visibility = showStopFlow ? Visibility.Visible : Visibility.Collapsed;

        foreach (var recordButton in _recordButtons)
        {
            recordButton.Content = isPaused ? "Enviar" : isRecording ? "Parar" : "Gravar";
            recordButton.Background = isPaused
                ? Brush("#1E4E3D")
                : isRecording
                    ? Brush("#7F1D1D")
                    : Brush("#1D4A6E");
            recordButton.BorderBrush = isPaused
                ? Brush("#4ADE80")
                : isRecording
                    ? Brush("#F87171")
                    : Brush("#62C9FF");
            recordButton.ToolTip = isPaused
                ? "Finalizar gravação pausada, transcrever, enviar ao Panda e falar"
                : isRecording
                    ? "Parar gravação, transcrever, enviar ao Panda e falar"
                    : "Gravar e ao parar: transcrever, revisar PT-BR, enviar ao Panda e falar";
        }

        foreach (var pauseButton in _pauseButtons)
        {
            pauseButton.IsEnabled = isRecording;
            if ((pauseButton.Tag as bool?) != isPaused)
            {
                pauseButton.Content = isPaused ? CreateResumeIcon() : CreatePauseIcon();
                pauseButton.Tag = isPaused;
            }
            pauseButton.Background = isPaused
                ? Brush("#854D0E")
                : isRecording
                    ? Brush("#1E3A5F")
                    : Brush("#1D334D");
            pauseButton.BorderBrush = isPaused
                ? Brush("#FACC15")
                : isRecording
                    ? Brush("#62C9FF")
                    : Brush("#4A78A8");
            pauseButton.ToolTip = isPaused
                ? "Continuar gravação pausada"
                : "Pausar gravação (interrompe sem salvar, podendo continuar depois)";
        }

        foreach (var abortButton in _abortButtons)
        {
            abortButton.IsEnabled = isRecording;
            abortButton.Background = isRecording ? Brush("#7F1D1D") : Brush("#3F1D24");
            abortButton.BorderBrush = isRecording ? Brush("#F87171") : Brush("#8B3A46");
        }

        foreach (var (button, module) in _moduleButtons)
        {
            var isOpen = _workspace.IsModuleVisible(module);
            button.Background = isOpen ? Brush("#1D4A6E") : Brush("#233B56");
            button.BorderBrush = isOpen ? Brush("#6ED8FF") : Brush("#436B90");
        }
    }

    private UIElement CreateVoiceBar()
    {
        var voiceBar = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 1, 0, 3) };

        var recordColumn = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(4, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom
        };

        var miniControls = new UniformGrid
        {
            Columns = 2,
            Rows = 1,
            Margin = new Thickness(0, 0, 0, 2)
        };

        var pauseButton = new Button
        {
            Width = 23,
            Height = 15,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, 1, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = CreatePauseIcon(),
            Tag = false,
            IsEnabled = false,
            Background = Brush("#1D334D"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#4A78A8"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = "Pausar gravação (interrompe sem salvar, podendo continuar depois)"
        };
        pauseButton.Click += (_, _) => _workspace.Host.StudioTogglePauseRecord();
        _pauseButtons.Add(pauseButton);
        miniControls.Children.Add(pauseButton);

        var abortButton = new Button
        {
            Width = 23,
            Height = 15,
            MinWidth = 0,
            MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(1, 0, 0, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = CreateStopIcon(),
            IsEnabled = false,
            Background = Brush("#3F1D24"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#8B3A46"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = "Cancelar e abortar gravação (descarta o áudio)"
        };
        abortButton.Click += (_, _) => _workspace.Host.StudioAbortRecord();
        _abortButtons.Add(abortButton);
        miniControls.Children.Add(abortButton);

        var recordButton = new Button
        {
            Content = "Gravar",
            MinWidth = 48,
            MinHeight = 0,
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(0),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Background = Brush("#1D4A6E"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#62C9FF"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = "Gravar e ao parar: transcrever, revisar PT-BR, enviar ao Panda e falar"
        };
        recordButton.Click += (_, _) => _workspace.Host.StudioToggleRecord();
        _recordButtons.Add(recordButton);

        recordColumn.Children.Add(miniControls);
        recordColumn.Children.Add(recordButton);
        _recordColumns.Add(recordColumn);
        DockPanel.SetDock(recordColumn, Dock.Right);
        voiceBar.Children.Add(recordColumn);

        var stopFlowButton = new Button
        {
            Content = "■ Parar fluxo",
            MinWidth = 64,
            MinHeight = 0,
            Padding = new Thickness(6, 2, 6, 2),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 9.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Bottom,
            Visibility = Visibility.Collapsed,
            Background = Brush("#991B1B"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#FCA5A5"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            ToolTip = "Interromper a IA atual e cancelar as próximas etapas do fluxo"
        };
        stopFlowButton.Click += (_, _) => _workspace.Host.StudioStopAiFlow();
        _stopFlowButtons.Add(stopFlowButton);
        DockPanel.SetDock(stopFlowButton, Dock.Right);
        voiceBar.Children.Add(stopFlowButton);

        var pickVoiceButton = new Button
        {
            Content = "Voz ▾",
            MinHeight = 0,
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 9.5,
            FontWeight = FontWeights.SemiBold,
            Background = Brush("#173350"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#4A78A8"),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Bottom,
            ToolTip = "Escolher voz padrão do Panda (sem modal)"
        };
        pickVoiceButton.Click += (_, _) => OpenDefaultVoicePickerMenu();
        DockPanel.SetDock(pickVoiceButton, Dock.Right);
        voiceBar.Children.Add(pickVoiceButton);

        var activeVoiceText = new TextBlock
        {
            Foreground = Brush("#C9DEF0"),
            FontSize = 9.5,
            Margin = new Thickness(0, 0, 0, 2),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        _activeVoiceTexts.Add(activeVoiceText);
        voiceBar.Children.Add(activeVoiceText);

        return voiceBar;
    }

    private static UIElement CreatePauseIcon()
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        panel.Children.Add(new Rectangle
        {
            Width = 2.2,
            Height = 7,
            RadiusX = 0.5,
            RadiusY = 0.5,
            Fill = Brushes.White,
            Margin = new Thickness(0, 0, 2, 0),
            IsHitTestVisible = false
        });
        panel.Children.Add(new Rectangle
        {
            Width = 2.2,
            Height = 7,
            RadiusX = 0.5,
            RadiusY = 0.5,
            Fill = Brushes.White,
            IsHitTestVisible = false
        });
        return panel;
    }

    private static UIElement CreateResumeIcon() => new System.Windows.Shapes.Path
    {
        Data = Geometry.Parse("M 0,0 L 6,3.5 L 0,7 Z"),
        Width = 6,
        Height = 7,
        Stretch = Stretch.Fill,
        Fill = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    private static UIElement CreateStopIcon() => new Rectangle
    {
        Width = 6.5,
        Height = 6.5,
        RadiusX = 1,
        RadiusY = 1,
        Fill = Brushes.White,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    private void BuildFaces()
    {
        AddFace("VOZ AI",
            [
                ("Áudio & STT", "module:AudioCapture"),
                ("Transcrição", "module:Transcript"),
                ("Voz & Síntese", "module:VoiceControls"),
                ("Resposta do Pet", "module:PetReply"),
                ("Campo Vivo", "module:LiveDraft"),
                ("Janela Completa", "action:full-window")
            ],
            0, 0, 0, 0, 0.86, CreateVoiceBar());

        AddFace("CONTROLE",
            [
                ("Gravar / Parar", "action:record"),
                ("Transcrever", "action:transcribe"),
                ("Revisar PT-BR", "action:proofread"),
                ("Enviar ao Pet", "action:ask"),
                ("Ouvir Resposta", "action:speak"),
                ("Parar Voz", "action:stop-speaking")
            ],
            0, 90, 0.86, 0, 0, CreateVoiceBar());

        AddFace("CAMPO VIVO",
            [
                ("Novo Chamado", "draft:ticket"),
                ("Nova Tarefa", "draft:task"),
                ("Novo Texto", "draft:text"),
                ("Juntar Tudo", "draft:assemble"),
                ("Abrir no Editor", "draft:editor"),
                ("Abrir em Tarefas", "draft:tasks")
            ],
            0, 180, 0, 0, -0.86, CreateVoiceBar());

        AddFace("FISH & IA",
            [
                ("Formatar p/ Fish", "action:fish-format"),
                ("Direcionar IA (Fish)", "action:fish-direct"),
                ("Ler Transcrição", "action:read-transcript"),
                ("Reproduzir Último", "action:replay-fish"),
                ("Configurar IAs…", "action:config-ai"),
                ("Converter Mídia", "action:converter")
            ],
            0, -90, -0.86, 0, 0, CreateVoiceBar());

        AddFace("PIPS",
            [
                ("Todos em PiP", "pip:all-on"),
                ("Restaurar Todos", "pip:all-off"),
                ("Organizar Grade", "pip:arrange"),
                ("Kit Ditado (3 PiPs)", "kit:dictation"),
                ("Kit Conversa (3 PiPs)", "kit:chat"),
                ("Ocultar Módulos", "pip:hide-all")
            ],
            -90, 0, 0, 0.86, 0, CreateVoiceBar());

        AddFace("MONITOR",
            [
                ("Monitor IA / GPU", "module:HardwareMonitor"),
                ("Raio-X Pipeline", "module:PipelineXray"),
                ("Abrir WAV", "action:open-wav"),
                ("Salvar Áudio Fish", "action:save-fish-audio"),
                ("Cancelar Operação", "action:cancel"),
                ("Fechar Estúdio", "action:close")
            ],
            90, 0, 0, -0.86, 0, CreateVoiceBar());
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
            Padding = new Thickness(8)
        };

        var layout = new Grid();
        var hasExtra = headerExtra is not null;
        layout.RowDefinitions.Add(new RowDefinition { Height = hasExtra ? GridLength.Auto : new GridLength(28) });
        if (hasExtra)
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var heading = new TextBlock
        {
            Text = title,
            Foreground = Brush("#6ED8FF"),
            FontSize = hasExtra ? 13.5 : 15,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = hasExtra ? new Thickness(0, 0, 0, 1) : new Thickness(0)
        };
        layout.Children.Add(heading);

        if (headerExtra is not null)
        {
            Grid.SetRow(headerExtra, 1);
            layout.Children.Add(headerExtra);
        }

        var grid = new UniformGrid { Columns = 2, Rows = 3 };
        Grid.SetRow(grid, hasExtra ? 2 : 1);

        foreach (var (label, action) in buttons)
        {
            var button = new Button
            {
                Content = new TextBlock
                {
                    Text = label,
                    Margin = new Thickness(0),
                    LineHeight = 11.5,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center
                },
                ToolTip = label,
                Tag = action,
                MinWidth = 0,
                MinHeight = 0,
                Padding = new Thickness(3, 2, 3, 2),
                Margin = new Thickness(2),
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brush("#233B56"),
                Foreground = Brushes.White,
                BorderBrush = Brush("#436B90"),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };

            if (action.StartsWith("module:", StringComparison.Ordinal) &&
                Enum.TryParse<PetVoiceStudioModule>(action[7..], out var module))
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
            Enum.TryParse<PetVoiceStudioModule>(action[7..], out var module))
        {
            _workspace.OpenOrFocus(module);
            return;
        }

        switch (action)
        {
            case "action:full-window":
                PetVoiceStudioWorkspace.OpenFullClassicWindow();
                break;
            case "action:record":
                _workspace.Host.StudioToggleRecord();
                break;
            case "action:transcribe":
                _workspace.Host.StudioTranscribe();
                break;
            case "action:proofread":
                _workspace.Host.StudioProofread();
                break;
            case "action:ask":
                _workspace.Host.StudioAskPet();
                break;
            case "action:speak":
                _workspace.Host.StudioSpeakReply();
                break;
            case "action:stop-speaking":
                _workspace.Host.StudioStopSpeaking();
                break;
            case "draft:ticket":
                _workspace.StartDraftSlotWithFocus(_workspace.Host.StudioStartTicket);
                break;
            case "draft:task":
                _workspace.StartDraftSlotWithFocus(_workspace.Host.StudioStartTask);
                break;
            case "draft:text":
                _workspace.StartDraftSlotWithFocus(_workspace.Host.StudioStartText);
                break;
            case "draft:assemble":
                _workspace.StartDraftSlotWithFocus(_workspace.Host.StudioAssembleDraft);
                break;
            case "draft:editor":
                _workspace.Host.StudioOpenDraftInEditor();
                break;
            case "draft:tasks":
                _workspace.Host.StudioOpenDraftAsTask();
                break;
            case "action:fish-format":
                _workspace.Host.StudioFormatForFish();
                break;
            case "action:fish-direct":
                _workspace.Host.StudioAiDirectFish();
                break;
            case "action:read-transcript":
                _workspace.Host.StudioReadTranscript();
                break;
            case "action:replay-fish":
                _workspace.Host.StudioReplayFish();
                break;
            case "action:config-ai":
                _workspace.Host.StudioConfigAi();
                break;
            case "action:converter":
                _workspace.Host.StudioConvertMedia();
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
            case "kit:dictation":
                _workspace.OpenPresetKit(PetVoiceStudioModule.AudioCapture, PetVoiceStudioModule.Transcript, PetVoiceStudioModule.LiveDraft);
                break;
            case "kit:chat":
                _workspace.OpenPresetKit(PetVoiceStudioModule.Transcript, PetVoiceStudioModule.VoiceControls, PetVoiceStudioModule.PetReply);
                break;
            case "pip:hide-all":
                _workspace.HideAllModules();
                break;
            case "action:open-wav":
                _workspace.Host.StudioOpenWav();
                break;
            case "action:save-fish-audio":
                _workspace.Host.StudioSaveFishAudio();
                break;
            case "action:cancel":
                _workspace.Host.StudioCancel();
                break;
            case "action:close":
                Close();
                break;
        }
    }

    private void ExtendContextMenu(ContextMenu menu)
    {
        var modulesMenu = new MenuItem { Header = "Módulos PiP da IA de Voz" };
        modulesMenu.SubmenuOpened += (_, _) =>
        {
            foreach (var item in modulesMenu.Items)
            {
                if (item is MenuItem { Tag: PetVoiceStudioModule module } menuItem)
                    menuItem.IsChecked = _workspace.IsModuleVisible(module);
            }
        };

        foreach (var descriptor in PetVoiceStudioModules.All)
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

        var openFull = new MenuItem { Header = "Abrir Janela Completa (Pet AI · Voz)" };
        openFull.Click += (_, _) => PetVoiceStudioWorkspace.OpenFullClassicWindow();

        var defaultVoiceMenu = new MenuItem { Header = "🎙️ Voz padrão do Panda" };
        defaultVoiceMenu.SubmenuOpened += (_, _) => BuildDefaultVoiceMenuItems(defaultVoiceMenu.Items);
        defaultVoiceMenu.Items.Add(new MenuItem { Header = "Carregando vozes…", IsEnabled = false });

        menu.Items.Insert(0, defaultVoiceMenu);
        menu.Items.Insert(1, modulesMenu);
        menu.Items.Insert(2, pipAllOn);
        menu.Items.Insert(3, pipAllOff);
        menu.Items.Insert(4, arrange);
        menu.Items.Insert(5, hideAll);
        menu.Items.Insert(6, openFull);
        menu.Items.Insert(7, new Separator());
    }

    private void OpenDefaultVoicePickerMenu()
    {
        var menu = new ContextMenu
        {
            PlacementTarget = this,
            Placement = PlacementMode.MousePoint
        };
        BuildDefaultVoiceMenuItems(menu.Items);
        menu.IsOpen = true;
    }

    private void BuildDefaultVoiceMenuItems(ItemCollection items)
    {
        items.Clear();

        var saved = _workspace.Host.StudioSavedDefaultVoice;
        var current = _workspace.Host.StudioCurrentVoiceSelection;
        var activeEngine = saved.Engine ?? current.Engine;
        var activeRegion = saved.Engine.HasValue ? saved.Region : current.Region;
        var activeVoiceId = saved.Engine.HasValue ? saved.VoiceId : current.VoiceId;

        foreach (var engine in _workspace.Host.StudioVoiceEngines)
        {
            var capturedEngine = engine.Id;
            if (!engine.SelectsVoice)
            {
                var item = new MenuItem
                {
                    Header = engine.Label,
                    IsCheckable = true,
                    IsChecked = activeEngine == capturedEngine
                };
                item.Click += (_, _) => _workspace.Host.StudioSelectAndSaveDefaultVoice(capturedEngine, null, null);
                items.Add(item);
                continue;
            }

            var engineItem = new MenuItem
            {
                Header = engine.Label,
                IsChecked = activeEngine == capturedEngine
            };

            if (engine.UsesRegion)
            {
                foreach (var region in _workspace.Host.StudioVoiceRegions)
                {
                    var capturedRegion = region;
                    var regionItem = new MenuItem
                    {
                        Header = region,
                        IsChecked = activeEngine == capturedEngine &&
                                    string.Equals(activeRegion, capturedRegion, StringComparison.OrdinalIgnoreCase)
                    };
                    var voices = _workspace.Host.StudioListVoicesFor(capturedEngine, capturedRegion);
                    AddVoiceEntries(regionItem.Items, capturedEngine, capturedRegion, voices, activeEngine, activeVoiceId);
                    engineItem.Items.Add(regionItem);
                }
            }
            else
            {
                var voices = _workspace.Host.StudioListVoicesFor(capturedEngine, null);
                AddVoiceEntries(engineItem.Items, capturedEngine, null, voices, activeEngine, activeVoiceId);
            }

            items.Add(engineItem);
        }
    }

    private void AddVoiceEntries(
        ItemCollection target,
        PetVoiceEngine engine,
        string? region,
        IReadOnlyList<PetLocalVoice> voices,
        PetVoiceEngine? activeEngine,
        string activeVoiceId)
    {
        if (voices.Count == 0)
        {
            target.Add(new MenuItem { Header = "(nenhuma voz instalada)", IsEnabled = false });
            return;
        }

        foreach (var voice in voices)
        {
            var capturedVoiceId = voice.Id;
            var item = new MenuItem
            {
                Header = voice.DisplayName,
                IsCheckable = true,
                IsChecked = activeEngine == engine &&
                            (string.Equals(activeVoiceId, capturedVoiceId, StringComparison.OrdinalIgnoreCase) ||
                             (string.IsNullOrWhiteSpace(activeVoiceId) && ReferenceEquals(voice, voices[0])))
            };
            item.Click += (_, _) => _workspace.Host.StudioSelectAndSaveDefaultVoice(engine, region, capturedVoiceId);
            target.Add(item);
        }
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

