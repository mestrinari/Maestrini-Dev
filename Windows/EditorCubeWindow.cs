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
    private ConsoleWindow _editor;
    private readonly ComboBox _editorPicker = new() { MinWidth = 170, Height = 26, Margin = new Thickness(4, 2, 4, 4) };
    private bool _refreshingPicker;
    private readonly List<ConsoleWindow> _subscribedEditors = new();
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
    private Window? _activeToolsPanel;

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
        Width = 520;
        Height = 600;
        MinWidth = 400;
        MinHeight = 460;
        Background = Brush("Transparent");
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;

        var root = new Grid { Margin = new Thickness(8) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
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
        var targetRow = new DockPanel { LastChildFill = true };
        targetRow.Children.Add(new TextBlock { Text = "EDITOR ATIVO", Foreground = Brush("#91C9EC"), FontSize = 10, Margin = new Thickness(5, 7, 5, 3) });
        DockPanel.SetDock(targetRow.Children[0], Dock.Left);
        targetRow.Children.Add(_editorPicker);
        Grid.SetRow(targetRow, 1);
        root.Children.Add(targetRow);
        _editorPicker.DisplayMemberPath = "EditorDisplayName";
        _editorPicker.SelectionChanged += (_, _) =>
        {
            if (!_refreshingPicker && _editorPicker.SelectedItem is ConsoleWindow chosen) SelectEditor(chosen);
        };
        ConsoleWindow.EditorListChanged += OnEditorListChanged;
        RefreshEditorPicker();
        Grid.SetRow(_surface, 2);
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
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        _cube = new CubeController(this);
        _cube.BuildContextMenu(ExtendContextMenu);
        SelectEditor(editor);
        Closed += (_, _) => { _activeToolsPanel?.Close(); _cube.DetachEvents(); ConsoleWindow.EditorListChanged -= OnEditorListChanged;
            foreach (var editorWindow in _subscribedEditors) editorWindow.EditorIdentityChanged -= OnEditorIdentityChanged; };
    }

    private void OnEditorListChanged(object? sender, EventArgs e)
    {
        RefreshEditorPicker();
        if (ConsoleWindow.AvailableEditors.Count > 0)
        {
            _cube.BuildContextMenu(ExtendContextMenu);
            Title = $"Editor 3D — {_editor.EditorDisplayName}";
        }
    }

    private void OnEditorIdentityChanged(object? sender, EventArgs e) => _editorPicker.Items.Refresh();

    private void RefreshEditorPicker()
    {
        _refreshingPicker = true;
        try
        {
            var editors = ConsoleWindow.AvailableEditors;
            foreach (var known in _subscribedEditors) known.EditorIdentityChanged -= OnEditorIdentityChanged;
            _subscribedEditors.Clear();
            foreach (var known in editors)
            {
                known.EditorIdentityChanged += OnEditorIdentityChanged;
                _subscribedEditors.Add(known);
            }
            _editorPicker.ItemsSource = null;
            _editorPicker.ItemsSource = editors;
            if (!editors.Contains(_editor)) _editor = editors.FirstOrDefault() ?? _editor;
            _editorPicker.SelectedItem = editors.Contains(_editor) ? _editor : null;
            _editorPicker.IsEnabled = editors.Count > 0;
            if (editors.Count == 0) Close();
        }
        finally { _refreshingPicker = false; }
    }

    public void SelectEditor(ConsoleWindow editor)
    {
        if (!ConsoleWindow.AvailableEditors.Contains(editor)) return;
        _editor = editor;
        RefreshEditorPicker();
        _activeToolsPanel?.Close();
        _cube.BuildContextMenu(ExtendContextMenu);
        Title = $"Editor 3D — {editor.EditorDisplayName}";
    }

    private void BuildFaces()
    {
        AddFace("ARQUIVOS", new[] { ("Novo / Abrir", "group:files"), ("Salvar", "group:save"), ("Rascunhos", "group:drafts"), ("Exportar", "group:export"), ("Janela", "group:window"), ("Ajuda", "group:help") }, 0, 0, 0, 0, 0.86);
        AddFace("EDIÇÃO", new[] { ("Área de transferência", "group:clipboard"), ("Histórico", "group:history"), ("Seleção", "group:selection"), ("Linhas", "group:lines"), ("Texto", "group:text"), ("Formatação", "group:formatting") }, 0, 90, 0.86, 0, 0);
        AddFace("LINGUAGENS", new[] { ("Todos os formatos", "group:languages-all"), ("Indentação", "group:indent"), ("Formatar código", "group:codeformat"), ("Extensões", "group:extensions"), ("Texto", "group:text"), ("Arquivo", "group:files") }, 0, 180, 0, 0, -0.86);
        AddFace("FONTE", new[] { ("Família...", "dialog:family"), ("Peso...", "dialog:weight"), ("Tamanho...", "dialog:size"), ("Cores por tipo...", "dialog:category-colors"), ("Todos...", "dialog:all"), ("Restaurar", "group:reset-font") }, 0, -90, -0.86, 0, 0);
        AddFace("LOCALIZAR", new[] { ("Buscar texto", "group:find"), ("Substituir", "group:replace"), ("Ir para", "group:navigate"), ("Blocos", "group:folds"), ("Seleção", "group:searchselection"), ("Limpeza", "group:cleanup") }, -90, 0, 0, 0.86, 0);
        AddFace("VISUAL", new[] { ("Fundo", "group:background"), ("Transparência", "group:transparency"), ("Linhas / Guias", "group:guides"), ("Tipografia", "group:visual-font"), ("Janela", "group:visual-window"), ("Exibição", "group:display") }, 90, 0, 0, -0.86, 0);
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
                Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                ToolTip = label, Tag = action, Margin = new Thickness(3),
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
        if (action == "group:languages-all") _editor.OpenLanguageOptions();
        else if (action.StartsWith("group:", StringComparison.Ordinal)) ShowToolsPanel(action[6..]);
        else if (action == "dialog:category-colors") _editor.OpenCategoryColorsDialog();
        else if (action.StartsWith("dialog:", StringComparison.Ordinal)) _editor.OpenTypographyDialog(action[7..]);
        else if (action.StartsWith("lang:", StringComparison.Ordinal)) _editor.OpenLanguageOptions(action[5..]);
        else if (action.StartsWith("indent:", StringComparison.Ordinal) && int.TryParse(action[7..], out var indent)) _editor.ChooseIndent(indent);
        else if (action.StartsWith("background:", StringComparison.Ordinal)) _editor.ChooseBackgroundColor((Color)ColorConverter.ConvertFromString(action[11..]));
        else if (action.StartsWith("transparent:", StringComparison.Ordinal) && double.TryParse(action[12..], out var transparent)) _editor.ChooseBackgroundOpacity(1 - transparent / 100.0);
        else _editor.ExecuteEditorCommand(action);
    }

    private static readonly Dictionary<string, (string Title, (string Label, string Action)[] Options)> ToolGroups = new()
    {
        ["languages-all"] = ("Todos os tipos de arquivos", new[] { ("Texto .txt", "lang:TXT"), ("Markdown .md", "lang:.md"), ("TXTToMarkdown .md", "lang:TXTToMarkdown"), ("C# .cs", "lang:.cs"), ("C#LogTOJSON .json", "lang:C#LogTOJSON"), ("JavaScript .js", "lang:JS"), ("JSX .jsx", "lang:JSX"), ("TSX .tsx", "lang:TSX"), ("TypeScript .ts", "lang:TS"), ("Tipos .types.ts", "lang:TYPES.TS"), ("Schema .schema.ts", "lang:SCHEMA.TS"), ("Estilos .styles.ts", "lang:STYLES.TS"), ("Testes .test.ts", "lang:TEST.TS"), ("Spec .spec.ts", "lang:SPEC.TS"), ("Config .config.ts", "lang:CONFIG.TS"), ("Declarações .d.ts", "lang:D.TS"), ("JSON .json", "lang:JSON"), ("CSS .css", "lang:CSS") }),
        ["files"] = ("Novo e abrir", new[] { ("Novo documento", "new"), ("Abrir arquivo...", "open"), ("Nova nota de tarefa", "task-note-new"), ("Abrir arquivo .manote...", "task-note-open") }),
        ["save"] = ("Salvar arquivos", new[] { ("Salvar", "save"), ("Salvar como...", "save-as"), ("Salvar rascunho", "draft"), ("Salvar como nota de tarefa...", "task-note-save-as") }),
        ["drafts"] = ("Rascunhos e notas", new[] { ("Salvar rascunho atual", "draft"), ("Gerenciar rascunhos...", "drafts"), ("Nova nota de tarefa", "task-note-new"), ("Salvar como nota de tarefa...", "task-note-save-as") }),
        ["export"] = ("Arquivo", new[] { ("Salvar como...", "save-as"), ("Copiar todo o texto", "copy-all") }),
        ["window"] = ("Janela do editor", new[] { ("Fixar / soltar no topo", "topmost"), ("Exibir cubo", "cube"), ("Fechar editor", "close") }),
        ["help"] = ("Ajuda e atalhos", new[] { ("Localizar  Ctrl+F", "find"), ("Salvar  Ctrl+S", "save"), ("Pesquisar/substituir", "replace") }),
        ["clipboard"] = ("Área de transferência", new[] { ("Copiar  Ctrl+C", "copy"), ("Colar (rico em TXT)  Ctrl+V", "paste"), ("Colar sem estilos  Ctrl+Shift+V", "paste-plain"), ("Converter para texto simples", "convert-plain-text"), ("Colar do histórico (5)", "paste-history"), ("Recortar  Ctrl+X", "cut"), ("Copiar tudo", "copy-all") }),
        ["history"] = ("Histórico", new[] { ("Desfazer  Ctrl+Z", "undo"), ("Refazer  Ctrl+Y", "redo") }),
        ["selection"] = ("Seleção", new[] { ("Selecionar tudo", "select-all"), ("Excluir seleção", "delete"), ("Duplicar seleção / linha", "duplicate-line") }),
        ["lines"] = ("Operações nas linhas", new[] { ("Duplicar linha", "duplicate-line"), ("Excluir linha", "delete-line"), ("Ir para linha...", "goto-line") }),
        ["text"] = ("Transformações de texto", new[] { ("Converter em maiúsculas", "uppercase"), ("Converter em minúsculas", "lowercase"), ("camelCase", "camel"), ("PascalCase", "pascal"), ("snake_case", "snake"), ("kebab-case", "kebab"), ("CONSTANT_CASE", "constant"), ("Title Case", "title-case"), ("Remover espaços finais", "trim-lines"), ("Remover linhas vazias", "trim-empty") }),
        ["formatting"] = ("Formatação", new[] { ("Formatar documento", "format"), ("Formatar Log → C# (C#LogTOJSON)", "format-log-csharp"), ("Formatar TXT → JSON (.json)", "format-txt-json"), ("Formatar TXT → Markdown (.md)", "format-txt-markdown"), ("Configurar recuo e linhas vazias...", "format-options"), ("Remover linhas vazias", "trim-empty"), ("Remover espaços finais", "trim-lines") }),
        ["programming"] = ("Linguagens de programação", new[] { ("C#", "lang:C#"), ("C#LogTOJSON", "lang:C#LogTOJSON"), ("Arquivo .cs", "lang:.cs"), ("JavaScript", "lang:JS"), ("JSX", "lang:JSX"), ("TSX", "lang:TSX") }),
        ["markup"] = ("Linguagens de marcação", new[] { ("Markdown", "lang:Markdown"), ("TXTToMarkdown .md", "lang:TXTToMarkdown"), ("Arquivo .md", "lang:.md"), ("Texto comum", "lang:TXT") }),
        ["data"] = ("Dados e estilos", new[] { ("JSON", "lang:JSON"), ("C#LogTOJSON .json", "lang:C#LogTOJSON"), ("CSS", "lang:CSS"), ("Texto comum", "lang:TXT") }),
        ["indent"] = ("Indentação", new[] { ("Recuo personalizado...", "indent-options"), ("Formatar código", "format"), ("Remover linhas vazias", "trim-empty") }),
        ["codeformat"] = ("Formatação de código", new[] { ("Formatar documento", "format"), ("Formatar Log → C# (C#LogTOJSON)", "format-log-csharp"), ("Formatar TXT → JSON (.json)", "format-txt-json"), ("Formatar TXT → Markdown (.md)", "format-txt-markdown"), ("Recolher blocos", "fold"), ("Expandir blocos", "unfold") }),
        ["extensions"] = ("Extensões e linguagem", new[] { (".cs — C#", "lang:.cs"), (".md — Markdown", "lang:.md"), (".jsx — JSX", "lang:JSX"), (".js — JavaScript", "lang:JS") }),
        ["reset-font"] = ("Restaurar tipografia", new[] { ("Limpar estilo de seleção", "clear-selection-font"), ("Restaurar estilos por tipo", "reset-type-font") }),
        ["find"] = ("Pesquisa de texto", new[] { ("Localizar...", "find"), ("Localizar próxima ocorrência", "find-next"), ("Localizar anterior", "find-previous"), ("Ir para linha...", "goto-line") }),
        ["replace"] = ("Substituição", new[] { ("Localizar e substituir...", "replace"), ("Converter em maiúsculas", "uppercase"), ("Converter em minúsculas", "lowercase") }),
        ["navigate"] = ("Navegação", new[] { ("Ir para número da linha", "goto-line"), ("Início do documento", "document-start"), ("Fim do documento", "document-end"), ("Próxima ocorrência", "find-next") }),
        ["folds"] = ("Recolhimento de blocos", new[] { ("Recolher todos", "fold"), ("Expandir todos", "unfold") }),
        ["searchselection"] = ("Texto selecionado", new[] { ("Localizar texto selecionado", "find-selection"), ("Copiar seleção", "copy"), ("Selecionar tudo", "select-all") }),
        ["cleanup"] = ("Limpeza", new[] { ("Remover espaços no final das linhas", "trim-lines"), ("Excluir linha atual", "delete-line"), ("Desfazer última edição", "undo") }),
        ["background"] = ("Cor do fundo", new[] { ("Verde escuro", "background:#123729"), ("Preto", "background:#000000"), ("Grafite", "background:#252A33"), ("Azul escuro", "background:#0D1820"), ("Branco", "background:#FFFFFF") }),
        ["transparency"] = ("Transparência somente do fundo", new[] { ("0% — sólido", "transparent:0"), ("25%", "transparent:25"), ("50%", "transparent:50"), ("75%", "transparent:75"), ("90%", "transparent:90"), ("100% — invisível", "transparent:100") }),
        ["guides"] = ("Linhas e guias", new[] { ("Mostrar / ocultar números de linha", "line-numbers"), ("Ativar / desativar quebra de linha", "wrap"), ("Recolher blocos", "fold"), ("Expandir blocos", "unfold") }),
        ["visual-font"] = ("Tipografia visual", new[] { ("Fonte por tipo...", "dialog:all"), ("Configurar fonte global...", "global-font"), ("Configurar fonte por tipo...", "dialog:all"), ("Cores por categoria...", "dialog:category-colors"), ("Cor de texto / seleção...", "dialog:color") }),
        ["visual-window"] = ("Comportamento da janela", new[] { ("Fixar / soltar no topo", "topmost"), ("Mostrar ferramentas", "cube"), ("Fechar editor", "close") }),
        ["display"] = ("Exibição", new[] { ("Números de linha", "line-numbers"), ("Quebra automática", "wrap"), ("Contar palavras", "word-count"), ("Ir para linha...", "goto-line") })
    };

    private void ShowToolsPanel(string key)
    {
        if (!ToolGroups.TryGetValue(key, out var group)) return;
        if (_activeToolsPanel != null) _activeToolsPanel.Close();
        var panel = new Window
        {
            Title = group.Title, Owner = this, Width = 360, Height = 420,
            MinHeight = 220, MinWidth = 300, ShowInTaskbar = false,
            WindowStyle = WindowStyle.ToolWindow, ResizeMode = ResizeMode.CanResize,
            Background = Brush("#14243B"), Foreground = Brushes.White,
            Left = Math.Min(SystemParameters.WorkArea.Right - 370, Left + ActualWidth + 8),
            Top = Math.Min(SystemParameters.WorkArea.Bottom - 440, Math.Max(SystemParameters.WorkArea.Top, Top + 30))
        };
        _activeToolsPanel = panel;
        var options = new StackPanel { Margin = new Thickness(12) };
        options.Children.Add(new TextBlock { Text = group.Title.ToUpperInvariant(), Foreground = Brush("#72D7FF"), FontWeight = FontWeights.Bold, Margin = new Thickness(4, 1, 4, 8) });
        foreach (var (label, action) in group.Options)
        {
            var button = new Button
            {
                Content = label, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brush("#233B56"), Foreground = Brushes.White,
                BorderBrush = Brush("#436B90"), Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(2, 3, 2, 3)
            };
            button.Click += (_, _) => InvokeAction(action);
            options.Children.Add(button);
        }
        panel.Content = new ScrollViewer { Content = options, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Closed += (_, _) => { if (ReferenceEquals(_activeToolsPanel, panel)) _activeToolsPanel = null; };
        panel.Show();
    }

    private void ExtendContextMenu(ContextMenu menu)
    {
        var tools = new MenuItem { Header = "Editor de texto — Todas as opções" };
        _editor.PopulateUnifiedEditorMenu(tools.Items);
        var categoryColors = new MenuItem { Header = "Cores por categoria..." };
        categoryColors.Click += (_, _) => _editor.OpenCategoryColorsDialog();
        tools.Items.Insert(0, new Separator());
        tools.Items.Insert(0, categoryColors);
        menu.Items.Insert(0, tools);
        menu.Items.Insert(1, new Separator());
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
