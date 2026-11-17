using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private static string ExtensionForLanguage(string language) => language switch
    {
        "Markdown" or ".md" => "md",
        "CS" or "C#" or ".cs" => "cs",
        "JS" => "js",
        "JSX" => "jsx",
        "TSX" => "tsx",
        "JSON" => "json",
        "CSS" => "css",
        _ => "txt"
    };

    private static string NormalizeFormatterLanguage(string language) => language switch
    {
        "C#" or ".cs" => "CS",
        "JS" or "JSX" => "TSX",
        "Markdown" or ".md" => "TXT",
        _ => language
    };

    private void ShowEditorCube()
    {
        if (_editorCube is { IsLoaded: true })
        {
            _editorCube.Activate();
            return;
        }

        _editorCube = new EditorCubeWindow(this)
        {
            Left = Math.Max(SystemParameters.WorkArea.Left, Left + Width + 12),
            Top = Math.Max(SystemParameters.WorkArea.Top, Top)
        };
        _editorCube.Closed += (_, _) => _editorCube = null;
        _editorCube.Show();
    }

    private void EditorTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (WindowState != WindowState.Normal) return;
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(MinHeight, Height + e.VerticalChange);
    }

    internal void ChooseLanguage(string language)
    {
        var item = LanguageBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(value => string.Equals(value.Content?.ToString(), language, StringComparison.OrdinalIgnoreCase));
        if (item != null) LanguageBox.SelectedItem = item;
    }

    internal void ChooseIndent(int spaces) => IndentBox.SelectedIndex = spaces == 4 ? 1 : 0;
    internal void ChooseFont(string family) => EditorTextBox.FontFamily = new FontFamily(family);
    internal void ChooseFontSize(double size) => EditorTextBox.FontSize = Math.Clamp(size, 9, 64);
    internal void ChangeFontSize(double delta) => ChooseFontSize(EditorTextBox.FontSize + delta);
    internal void ChooseFontWeight(FontWeight weight) => EditorTextBox.FontWeight = weight;
    internal void ChooseFontColor(Color color) => EditorTextBox.Foreground = new SolidColorBrush(color);
    internal void ChooseEditorOpacity(double opacity) => Opacity = Math.Clamp(opacity, 0.35, 1);
    private Color _editorBackgroundColor = Color.FromRgb(13, 24, 32);
    private double _editorBackgroundOpacity = 8.0 / 255.0;

    internal void ChooseBackgroundColor(Color color)
    {
        _editorBackgroundColor = Color.FromRgb(color.R, color.G, color.B);
        RefreshEditorBackground();
    }

    internal void ChooseBackgroundOpacity(double opacity)
    {
        _editorBackgroundOpacity = Math.Clamp(opacity, 0.0, 1.0);
        RefreshEditorBackground();
    }

    internal void ToggleEditorTopmost() => Topmost = !Topmost;

    private void RefreshEditorBackground()
    {
        var alpha = (byte)Math.Round(_editorBackgroundOpacity * 255);
        EditorSurfaceBorder.Background = new SolidColorBrush(Color.FromArgb(
            alpha, _editorBackgroundColor.R, _editorBackgroundColor.G, _editorBackgroundColor.B));
    }

    internal void AddEditorAppearanceMenu(ItemCollection items)
    {
        var background = new MenuItem { Header = "Cor do fundo do editor" };
        foreach (var option in new (string Label, Color Color)[]
        {
            ("Preto", Colors.Black),
            ("Azul escuro", Color.FromRgb(13, 24, 32)),
            ("Grafite", Color.FromRgb(37, 42, 51)),
            ("Cinza", Colors.Gray),
            ("Branco", Colors.White),
            ("Azul", Color.FromRgb(25, 60, 112)),
            ("Verde escuro", Color.FromRgb(18, 55, 41))
        })
        {
            var selected = option.Color;
            AddMenuItem(background.Items, option.Label, () => ChooseBackgroundColor(selected));
        }
        items.Add(background);

        var transparency = new MenuItem { Header = "Transparência do fundo do editor" };
        foreach (var percentage in new[] { 0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 })
        {
            var selected = percentage;
            AddMenuItem(transparency.Items, $"{selected}% transparente", () => ChooseBackgroundOpacity(1.0 - selected / 100.0));
        }
        items.Add(transparency);

        var fix = new MenuItem { Header = "Fixar editor no topo", IsCheckable = true, IsChecked = Topmost };
        fix.SubmenuOpened += (_, _) => fix.IsChecked = Topmost;
        fix.Click += (_, _) => { ToggleEditorTopmost(); fix.IsChecked = Topmost; };
        items.Add(fix);
    }

    internal void ToggleLineNumbers() => EditorTextBox.ShowLineNumbers = !EditorTextBox.ShowLineNumbers;
    internal void ToggleWrap()
    {
        EditorTextBox.WordWrap = !EditorTextBox.WordWrap;
        EditorTextBox.HorizontalScrollBarVisibility = EditorTextBox.WordWrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
    }

    internal void ExecuteEditorCommand(string command)
    {
        switch (command)
        {
            case "new": NewDocument(); break;
            case "open": OpenDocument(); break;
            case "save": SaveCurrentDocument(); break;
            case "save-as": SaveDocument(true); break;
            case "draft": SaveDraft(); break;
            case "drafts": OpenDraftsWindow(); break;
            case "copy": EditorTextBox.Copy(); break;
            case "cut": EditorTextBox.Cut(); break;
            case "paste": EditorTextBox.Paste(); break;
            case "undo": EditorTextBox.Undo(); break;
            case "redo": EditorTextBox.Redo(); break;
            case "select-all": EditorTextBox.SelectAll(); break;
            case "delete": EditorTextBox.SelectedText = ""; break;
            case "find": OpenFindReplace(false); break;
            case "replace": OpenFindReplace(true); break;
            case "fold": UpdateFoldings(); if (_folding != null) foreach (var f in _folding.AllFoldings) f.IsFolded = true; break;
            case "unfold": if (_folding != null) foreach (var f in _folding.AllFoldings) f.IsFolded = false; break;
            case "format": _ = FormatDocumentAsync(); break;
            case "wrap": ToggleWrap(); break;
            case "line-numbers": ToggleLineNumbers(); break;
            case "font-plus": ChangeFontSize(1); break;
            case "font-minus": ChangeFontSize(-1); break;
            case "cube": ShowEditorCube(); break;
            case "topmost": ToggleEditorTopmost(); break;
            case "close": Close(); break;
        }
    }

    private void BuildEditorContextMenu()
    {
        var menu = new ContextMenu();
        AddMenuItem(menu.Items, "Mostrar cubo de ferramentas", () => ShowEditorCube());
        menu.Items.Add(new Separator());
        AddMenuItem(menu.Items, "Desfazer", () => ExecuteEditorCommand("undo"), "Ctrl+Z");
        AddMenuItem(menu.Items, "Refazer", () => ExecuteEditorCommand("redo"), "Ctrl+Y");
        menu.Items.Add(new Separator());
        foreach (var (name, key) in new[] { ("Copiar", "copy"), ("Recortar", "cut"), ("Colar", "paste"), ("Selecionar tudo", "select-all") })
        {
            var selected = key;
            AddMenuItem(menu.Items, name, () => ExecuteEditorCommand(selected));
        }
        menu.Items.Add(new Separator());
        AddMenuItem(menu.Items, "Localizar", () => ExecuteEditorCommand("find"), "Ctrl+F");
        AddMenuItem(menu.Items, "Localizar e substituir", () => ExecuteEditorCommand("replace"), "Ctrl+H");
        AddMenuItem(menu.Items, "Salvar", () => ExecuteEditorCommand("save"), "Ctrl+S");
        AddMenuItem(menu.Items, "Salvar como", () => ExecuteEditorCommand("save-as"));
        AddMenuItem(menu.Items, "Rascunhos locais", () => ExecuteEditorCommand("drafts"));
        menu.Items.Add(new Separator());
        AddEditorAppearanceMenu(menu.Items);
        EditorTextBox.ContextMenu = menu;
        ContextMenu = menu;
    }

    internal static void AddMenuItem(ItemCollection items, string header, Action click, string shortcut = "")
    {
        var item = new MenuItem { Header = header, InputGestureText = shortcut };
        item.Click += (_, _) => click();
        items.Add(item);
    }

    private void OpenDraftsWindow()
    {
        RefreshDrafts();
        var dialog = new Window
        {
            Title = "Rascunhos locais", Owner = this, Width = 440, Height = 400,
            MinWidth = 320, MinHeight = 250, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(16, 27, 43)), Foreground = Brushes.White
        };
        var layout = new DockPanel { Margin = new Thickness(12) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var load = new Button { Content = "Abrir selecionado", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        var remove = new Button { Content = "Excluir selecionado", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4) };
        actions.Children.Add(load); actions.Children.Add(remove);
        DockPanel.SetDock(actions, Dock.Bottom); layout.Children.Add(actions);
        var list = new ListBox { DisplayMemberPath = "Title", ItemsSource = DraftsList.ItemsSource, Margin = new Thickness(0, 0, 0, 10) };
        layout.Children.Add(list);
        load.Click += (_, _) =>
        {
            if (list.SelectedItem == null) return;
            DraftsList.SelectedItem = list.SelectedItem;
            if (Equals(DraftsList.SelectedItem, list.SelectedItem)) dialog.Close();
        };
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem == null) return;
            DraftsList.SelectedItem = list.SelectedItem;
            DeleteDraft_Click(remove, new RoutedEventArgs());
            list.ItemsSource = DraftsList.ItemsSource;
        };
        dialog.Content = layout;
        dialog.ShowDialog();
    }

    private void OpenFindReplace(bool replace)
    {
        var dialog = new Window
        {
            Title = replace ? "Localizar e substituir" : "Localizar",
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 440, Height = replace ? 205 : 155, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(16, 27, 43)), Foreground = Brushes.White
        };
        var layout = new StackPanel { Margin = new Thickness(16) };
        var search = new TextBox { Text = EditorTextBox.SelectedText, Margin = new Thickness(0, 0, 0, 8), MinHeight = 27 };
        layout.Children.Add(search);
        TextBox? replacement = null;
        if (replace)
        {
            replacement = new TextBox { MinHeight = 27, Margin = new Thickness(0, 0, 0, 8) };
            layout.Children.Add(replacement);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var next = new Button { Content = "Próximo", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(4) };
        next.Click += (_, _) => FindNext(search.Text);
        buttons.Children.Add(next);
        if (replace)
        {
            var replaceOne = new Button { Content = "Substituir", Margin = new Thickness(4), Padding = new Thickness(12, 5, 12, 5) };
            replaceOne.Click += (_, _) =>
            {
                if (search.Text.Length == 0) return;
                if (string.Equals(EditorTextBox.SelectedText, search.Text, StringComparison.OrdinalIgnoreCase))
                    EditorTextBox.SelectedText = replacement!.Text;
                FindNext(search.Text);
            };
            buttons.Children.Add(replaceOne);
            var all = new Button { Content = "Substituir tudo", Margin = new Thickness(4), Padding = new Thickness(12, 5, 12, 5) };
            all.Click += (_, _) =>
            {
                if (search.Text.Length == 0) return;
                var value = EditorTextBox.Text;
                var result = System.Text.RegularExpressions.Regex.Replace(value, System.Text.RegularExpressions.Regex.Escape(search.Text),
                    _ => replacement!.Text, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, result);
            };
            buttons.Children.Add(all);
        }
        layout.Children.Add(buttons);
        dialog.Content = layout;
        dialog.Show();
        search.Focus();
    }

    private void FindNext(string query)
    {
        if (string.IsNullOrEmpty(query)) return;
        var text = EditorTextBox.Text;
        var start = EditorTextBox.SelectionStart + EditorTextBox.SelectionLength;
        var index = text.IndexOf(query, Math.Min(start, text.Length), StringComparison.OrdinalIgnoreCase);
        if (index < 0) index = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return;
        EditorTextBox.Select(index, query.Length);
        var line = EditorTextBox.Document.GetLineByOffset(index);
        EditorTextBox.ScrollToLine(line.LineNumber);
        EditorTextBox.Focus();
    }
}
