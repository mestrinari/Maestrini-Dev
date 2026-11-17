using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public sealed class EditorCubeWindow : Window, ICubeHost
{
    private readonly ConsoleWindow _editor;
    private readonly CubeController _cube;
    private readonly Viewport3D _viewport = new();
    private readonly ModelVisual3D _cubeRoot = new();
    private readonly Grid _surface = new();
    private readonly AxisAngleRotation3D _rx = new(new Vector3D(1, 0, 0), 0);
    private readonly AxisAngleRotation3D _ry = new(new Vector3D(0, 1, 0), 0);
    private readonly AxisAngleRotation3D _rz = new(new Vector3D(0, 0, 1), 0);
    private readonly ScaleTransform3D _scale = new(1.08, 1.08, 1.08);
    private readonly TranslateTransform3D _translation = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _transform = new();

    Window ICubeHost.Window => this;
    FrameworkElement ICubeHost.InteractionSurface => _surface;
    Viewport3D ICubeHost.Viewport => _viewport;
    ModelVisual3D ICubeHost.CubeRoot => _cubeRoot;
    AxisAngleRotation3D ICubeHost.RotationX3D => _rx;
    AxisAngleRotation3D ICubeHost.RotationY3D => _ry;
    AxisAngleRotation3D ICubeHost.RotationZ3D => _rz;
    ScaleTransform3D ICubeHost.PanelScale3D => _scale;
    TranslateTransform3D ICubeHost.PanelTranslate3D => _translation;
    TextBlock? ICubeHost.StatusText => _status;
    TextBlock? ICubeHost.TransformText => _transform;

    public EditorCubeWindow(ConsoleWindow editor)
    {
        _editor = editor;
        Title = "Editor 3D — Maestrini Dev";
        Width = 435;
        Height = 480;
        MinWidth = 345;
        MinHeight = 365;
        Background = Brush("#0B1322");
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = false;

        var root = new Grid { Margin = new Thickness(8) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = root;
        var title = new TextBlock
        {
            Text = "EDITOR 3D  ·  Arraste para girar  ·  Roda para trocar de face",
            FontSize = 11, Margin = new Thickness(8, 6, 0, 6), Foreground = Brush("#A5D8FF")
        };
        root.Children.Add(title);
        Grid.SetRow(_surface, 1);
        _surface.Background = Brushes.Transparent;
        root.Children.Add(_surface);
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
        var footer = new StackPanel { Margin = new Thickness(8, 3, 8, 6) };
        _status.FontSize = 10;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _status.Foreground = Brush("#C9DEF0");
        _transform.FontSize = 10;
        _transform.Foreground = Brush("#71CFF6");
        footer.Children.Add(_status);
        footer.Children.Add(_transform);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        _cube = new CubeController(this);
        _cube.BuildContextMenu(ExtendContextMenu);
        Closed += (_, _) => _cube.DetachEvents();
    }

    private void BuildFaces()
    {
        AddFace("ARQUIVOS", new[] { ("Novo", "new"), ("Abrir", "open"), ("Salvar", "save"), ("Salvar como", "save-as"), ("Rascunho", "draft"), ("Rascunhos", "drafts") }, 0, 0, 0, 0, 0.86);
        AddFace("EDIÇÃO", new[] { ("Copiar", "copy"), ("Colar", "paste"), ("Recortar", "cut"), ("Desfazer", "undo"), ("Refazer", "redo"), ("Selecionar", "select-all") }, 0, 90, 0.86, 0, 0);
        AddFace("LINGUAGENS", new[] { ("Markdown", "lang:Markdown"), ("C#", "lang:C#"), ("JS", "lang:JS"), ("JSX", "lang:JSX"), (".md", "lang:.md"), (".cs", "lang:.cs") }, 0, 180, 0, 0, -0.86);
        AddFace("FONTE", new[] { ("Fonte +", "font-plus"), ("Fonte −", "font-minus"), ("Negrito", "weight:bold"), ("Normal", "weight:normal"), ("Consolas", "font:Consolas"), ("Segoe UI", "font:Segoe UI") }, 0, -90, -0.86, 0, 0);
        AddFace("LOCALIZAR", new[] { ("Pesquisar", "find"), ("Substituir", "replace"), ("Formatar", "format"), ("Recolher", "fold"), ("Expandir", "unfold"), ("Indentar 4", "indent:4") }, -90, 0, 0, 0.86, 0);
        AddFace("VISUAL", new[] { ("Linhas", "line-numbers"), ("Quebra", "wrap"), ("Texto azul", "color:blue"), ("Texto branco", "color:white"), ("Transparência", "opacity:70"), ("Opaco", "opacity:100") }, 90, 0, 0, -0.86, 0);
    }

    private void AddFace(string title, (string Label, string Action)[] buttons, double angleX, double angleY, double offsetX, double offsetY, double offsetZ)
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
            Width = 250, Height = 250, Background = Brush("#14243B"),
            BorderBrush = Brush("#62C9FF"), BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(12)
        };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var heading = new TextBlock { Text = title, Foreground = Brush("#6ED8FF"), FontSize = 17, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        layout.Children.Add(heading);
        var grid = new UniformGrid { Columns = 2, Rows = 3 };
        Grid.SetRow(grid, 1);
        foreach (var (label, action) in buttons)
        {
            var button = new Button
            {
                Content = label, Tag = action, Margin = new Thickness(3),
                FontSize = 13, FontWeight = FontWeights.SemiBold,
                Background = Brush("#233B56"), Foreground = Brushes.White,
                BorderBrush = Brush("#436B90"), BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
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
        if (action.StartsWith("lang:", StringComparison.Ordinal)) _editor.ChooseLanguage(action[5..]);
        else if (action.StartsWith("font:", StringComparison.Ordinal)) _editor.ChooseFont(action[5..]);
        else if (action.StartsWith("weight:", StringComparison.Ordinal)) _editor.ChooseFontWeight(action[7..] == "bold" ? FontWeights.Bold : FontWeights.Normal);
        else if (action.StartsWith("color:", StringComparison.Ordinal)) _editor.ChooseFontColor(action[6..] == "blue" ? Colors.DeepSkyBlue : Colors.White);
        else if (action.StartsWith("opacity:", StringComparison.Ordinal) && double.TryParse(action[8..], out var percent)) _editor.ChooseEditorOpacity(percent / 100.0);
        else if (action.StartsWith("indent:", StringComparison.Ordinal) && int.TryParse(action[7..], out var indent)) _editor.ChooseIndent(indent);
        else _editor.ExecuteEditorCommand(action);
    }

    private void ExtendContextMenu(ContextMenu menu)
    {
        menu.Items.Insert(0, new Separator());
        var editorMenu = new MenuItem { Header = "Ferramentas de edição" };
        var formats = new MenuItem { Header = "Linguagem / formato" };
        foreach (var language in new[] { "TXT", "JSON", "TSX", "CSS", "CS", "Markdown", "C#", "JS", "JSX", ".md", ".cs" })
        {
            var selected = language;
            ConsoleWindow.AddMenuItem(formats.Items, selected, () => _editor.ChooseLanguage(selected));
        }
        editorMenu.Items.Add(formats);
        foreach (var (name, action) in new[]
        {
            ("Novo", "new"), ("Abrir arquivo", "open"), ("Salvar", "save"), ("Salvar como", "save-as"),
            ("Salvar rascunho", "draft"), ("Gerenciar rascunhos", "drafts"),
            ("Copiar", "copy"), ("Colar", "paste"), ("Recortar", "cut"),
            ("Desfazer", "undo"), ("Refazer", "redo"), ("Selecionar tudo", "select-all"),
            ("Pesquisar", "find"), ("Substituir", "replace"), ("Formatar", "format"),
            ("Recolher blocos", "fold"), ("Expandir blocos", "unfold"),
            ("Alternar numeração de linhas", "line-numbers"), ("Alternar quebra de linha", "wrap")
        })
        {
            var selected = action;
            ConsoleWindow.AddMenuItem(editorMenu.Items, name, () => InvokeAction(selected));
        }
        var fonts = new MenuItem { Header = "Família de fonte" };
        foreach (var font in new[] { "Consolas", "Cascadia Code", "JetBrains Mono", "Fira Code", "Segoe UI", "Arial", "Courier New" })
        {
            var selected = font;
            ConsoleWindow.AddMenuItem(fonts.Items, selected, () => _editor.ChooseFont(selected));
        }
        editorMenu.Items.Add(fonts);
        var sizes = new MenuItem { Header = "Tamanho da fonte" };
        foreach (var size in new[] { 10, 12, 14, 16, 18, 20, 24, 28, 32, 40 })
        {
            var selected = size;
            ConsoleWindow.AddMenuItem(sizes.Items, $"{selected} px", () => _editor.ChooseFontSize(selected));
        }
        editorMenu.Items.Add(sizes);
        var weights = new MenuItem { Header = "Peso da fonte" };
        ConsoleWindow.AddMenuItem(weights.Items, "Regular", () => _editor.ChooseFontWeight(FontWeights.Regular));
        ConsoleWindow.AddMenuItem(weights.Items, "Semibold", () => _editor.ChooseFontWeight(FontWeights.SemiBold));
        ConsoleWindow.AddMenuItem(weights.Items, "Bold", () => _editor.ChooseFontWeight(FontWeights.Bold));
        editorMenu.Items.Add(weights);
        var colors = new MenuItem { Header = "Cor do texto" };
        foreach (var (name, color) in new[] { ("Branco", Colors.White), ("Azul", Colors.DeepSkyBlue), ("Verde", Colors.LightGreen), ("Amarelo", Colors.Khaki), ("Rosa", Colors.LightPink), ("Cinza", Colors.LightGray) })
        {
            var selected = color;
            ConsoleWindow.AddMenuItem(colors.Items, name, () => _editor.ChooseFontColor(selected));
        }
        editorMenu.Items.Add(colors);
        var opacity = new MenuItem { Header = "Opacidade da janela de texto" };
        foreach (var percent in new[] { 100, 90, 80, 70, 60, 50, 40 })
        {
            var selected = percent;
            ConsoleWindow.AddMenuItem(opacity.Items, $"{selected}%", () => _editor.ChooseEditorOpacity(selected / 100.0));
        }
        editorMenu.Items.Add(opacity);
        var indent = new MenuItem { Header = "Recuo" };
        ConsoleWindow.AddMenuItem(indent.Items, "2 espaços", () => _editor.ChooseIndent(2));
        ConsoleWindow.AddMenuItem(indent.Items, "4 espaços", () => _editor.ChooseIndent(4));
        editorMenu.Items.Add(indent);
        ConsoleWindow.AddMenuItem(editorMenu.Items, "Mostrar editor de texto", () => { if (_editor.WindowState == WindowState.Minimized) _editor.WindowState = WindowState.Normal; _editor.Activate(); });
        menu.Items.Insert(0, editorMenu);
        var appearanceMenu = new MenuItem { Header = "Aparência do editor de texto" };
        _editor.AddEditorAppearanceMenu(appearanceMenu.Items);
        menu.Items.Insert(1, appearanceMenu);
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
