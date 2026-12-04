using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using MaestriniDev.Services;
using MaestriniDev.Windows.TaskNotes;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private static string ExtensionForLanguage(string language) => NoteLanguages.Get(language).Extension;
    private static string NormalizeFormatterLanguage(string language) => NoteLanguages.Get(language).Id;

    private void ShowEditorCube()
    {
        if (_sharedEditorCube is { IsLoaded: true })
        {
            _sharedEditorCube.SelectEditor(this);
            _sharedEditorCube.Activate();
            return;
        }

        _sharedEditorCube = new EditorCubeWindow(this)
        {
            Left = Math.Max(SystemParameters.WorkArea.Left, Left + Width + 12),
            Top = Math.Max(SystemParameters.WorkArea.Top, Top)
        };
        _sharedEditorCube.Closed += (_, _) => _sharedEditorCube = null;
        _sharedEditorCube.Show();
    }

    private void EditorTitle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (WindowState != WindowState.Normal) return;
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(MinHeight, Height + e.VerticalChange);
    }

    internal void ChooseLanguage(string language)
    {
        language = NoteLanguages.Get(language).Id;
        var item = LanguageBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(value => string.Equals(value.Content?.ToString(), language, StringComparison.OrdinalIgnoreCase));
        LanguageBox.SelectedItem = item ?? LanguageBox.Items.OfType<ComboBoxItem>().First(value => value.Content?.ToString() == "TXT");
        UpdateStatus();
    }

    internal void ChooseIndent(int spaces)
    {
        var next = Math.Clamp(spaces, 1, 16);
        if (!_loading && _draftId != null && next != _customIndentSize) _modified = true;
        _customIndentSize = next;
        EditorTextBox.Options.IndentationSize = _customIndentSize;
        EditorTextBox.Options.ConvertTabsToSpaces = true;
        UpdateStatus();
    }
    internal void ChooseFont(string family)
    {
        var font = new FontFamily(family);
        EditorTextBox.FontFamily = font;
        RichEditorBox.FontFamily = font;
        EditorTextBox.TextArea.TextView.Redraw();
    }
    internal void ChooseFontSize(double size)
    {
        var clamped = Math.Clamp(size, 6, 128);
        EditorTextBox.FontSize = clamped;
        RichEditorBox.FontSize = clamped;
        EditorTextBox.TextArea.TextView.Redraw();
    }
    internal void ChangeFontSize(double delta) => ChooseFontSize(EditorTextBox.FontSize + delta);
    internal void ChooseFontWeight(FontWeight weight)
    {
        EditorTextBox.FontWeight = weight;
        RichEditorBox.FontWeight = weight;
        EditorTextBox.TextArea.TextView.Redraw();
    }
    internal void ChooseFontColor(Color color)
    {
        var brush = new SolidColorBrush(color);
        EditorTextBox.Foreground = brush;
        RichEditorBox.Foreground = brush;
    }
    internal void ChooseEditorOpacity(double opacity) => Opacity = Math.Clamp(opacity, 0.35, 1);
    private Color _editorBackgroundColor = Color.FromRgb(18, 55, 41);
    private double _editorBackgroundOpacity = 0.5;

    internal void ChooseBackgroundColor(Color color)
    {
        _editorBackgroundColor = Color.FromRgb(color.R, color.G, color.B);
        RefreshEditorBackground();
        if (_isRichTextMode)
            RichClipboardPaste.EnsureReadableContrast(RichEditorBox.Document, _editorBackgroundColor);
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
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new Border { Width = 17, Height = 17,
                Margin = new Thickness(0, 0, 9, 0),
                Background = new SolidColorBrush(selected),
                BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
            row.Children.Add(new TextBlock { Text = $"{option.Label}  ({selected})", VerticalAlignment = VerticalAlignment.Center });
            var optionItem = new MenuItem { Header = row };
            optionItem.Click += (_, _) => ChooseBackgroundColor(selected);
            background.Items.Add(optionItem);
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
        RichEditorBox.HorizontalScrollBarVisibility = EditorTextBox.WordWrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        RichEditorBox.Document.PageWidth = EditorTextBox.WordWrap ? double.NaN : 4000;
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
            case "task-note-new": NewTaskNote(); break;
            case "task-note-save-as": SaveAsTaskNote(); break;
            case "task-note-open": OpenTaskNote(); break;
            case "task-note-list": TaskNotesListWindow.ShowManager(this); break;
            case "copy":
                if (_isRichTextMode) { RecordClipboardHistory(RichEditorBox.Selection.Text); RichEditorBox.Copy(); }
                else CopyWithHistory(false);
                break;
            case "copy-all":
                if (_isRichTextMode) { RecordClipboardHistory(RichClipboardPaste.ExtractPlainText(RichEditorBox.Document)); RichEditorBox.SelectAll(); RichEditorBox.Copy(); }
                else CopyWithHistory(true);
                break;
            case "cut":
                if (_isRichTextMode) { RecordClipboardHistory(RichEditorBox.Selection.Text); RichEditorBox.Cut(); }
                else { CopyWithHistory(false); EditorTextBox.SelectedText = ""; }
                break;
            case "paste":
                if (_isRichTextMode) RichEditorBox.Paste();
                else EditorTextBox.Paste();
                break;
            case "paste-plain": PastePlainText(); break;
            case "convert-plain-text": ConvertToPlainText(); break;
            case "rich-text":
            {
                var currentRtf = _isRichTextMode ? RichClipboardPaste.SaveRtfBase64(RichEditorBox.Document) : null;
                new RichTextPasteWindow(DocumentText, currentRtf, (plain, rtf) =>
                {
                    if (!string.IsNullOrWhiteSpace(rtf))
                        EnterRichTextModeFromRtfBase64(rtf);
                    else
                        DocumentText = plain;
                    _modified = true;
                    UpdateStatus();
                }) { Owner = this }.ShowDialog();
                break;
            }
            case "paste-history": OpenClipboardHistory(); break;
            case "format-options": OpenFormattingOptions(); break;
            case "indent-options": OpenFormattingOptions(); break;
            case "global-font": OpenGlobalFontPanel(); break;
            case "camel": TransformCase("camel"); break;
            case "pascal": TransformCase("pascal"); break;
            case "snake": TransformCase("snake"); break;
            case "kebab": TransformCase("kebab"); break;
            case "constant": TransformCase("constant"); break;
            case "title-case": TransformCase("title"); break;
            case "trim-empty": RemoveEmptyLines(); break;
            case "undo":
                if (_isRichTextMode) RichEditorBox.Undo();
                else EditorTextBox.Undo();
                break;
            case "redo":
                if (_isRichTextMode) RichEditorBox.Redo();
                else EditorTextBox.Redo();
                break;
            case "select-all":
                if (_isRichTextMode) RichEditorBox.SelectAll();
                else EditorTextBox.SelectAll();
                break;
            case "delete":
                if (_isRichTextMode) RichEditorBox.Selection.Text = "";
                else EditorTextBox.SelectedText = "";
                break;
            case "find": OpenFindReplace(false); break;
            case "find-selection": _lastSearch = EditorTextBox.SelectedText; if (_lastSearch.Length > 0) FindNext(_lastSearch); break;
            case "find-next": if (_lastSearch.Length > 0) FindNext(_lastSearch); else OpenFindReplace(false); break;
            case "find-previous": if (_lastSearch.Length > 0) FindPrevious(_lastSearch); else OpenFindReplace(false); break;
            case "goto-line": GoToLineDialog(); break;
            case "document-start": EditorTextBox.CaretOffset = 0; EditorTextBox.ScrollToLine(1); EditorTextBox.Focus(); break;
            case "document-end": EditorTextBox.CaretOffset = EditorTextBox.Document.TextLength; EditorTextBox.ScrollToLine(EditorTextBox.Document.LineCount); EditorTextBox.Focus(); break;
            case "duplicate-line": DuplicateCurrentLine(); break;
            case "delete-line": DeleteCurrentLine(); break;
            case "trim-lines": TrimTrailingSpaces(); break;
            case "uppercase": TransformSelectedText(true); break;
            case "lowercase": TransformSelectedText(false); break;
            case "word-count": ShowWordCount(); break;
            case "clear-selection-font": ClearSelectionStyle(); break;
            case "reset-type-font": ResetTypeStyles(); break;
            case "replace": OpenFindReplace(true); break;
            case "fold": UpdateFoldings(); if (_folding != null) foreach (var f in _folding.AllFoldings) f.IsFolded = true; break;
            case "unfold": if (_folding != null) foreach (var f in _folding.AllFoldings) f.IsFolded = false; break;
            case "format": _ = FormatDocumentAsync(); break;
            case "format-log-csharp": FormatLogToCSharp(); break;
            case "format-txt-json": FormatTxtToJson(); break;
            case "format-txt-markdown": FormatTxtToMarkdown(); break;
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
        PopulateUnifiedEditorMenu(menu.Items);
        EditorTextBox.ContextMenu = menu;
        RichEditorBox.ContextMenu = menu;
        ContextMenu = menu;
    }

    internal void PopulateUnifiedEditorMenu(ItemCollection items)
    {
        AddMenuItem(items, "Mostrar cubo de ferramentas", ShowEditorCube);
        var file = new MenuItem { Header = "Arquivo e rascunhos" };
        AddCommandGroup(file.Items, new[] { ("Novo", "new"), ("Abrir", "open"), ("Salvar", "save"), ("Salvar como", "save-as"), ("Salvar rascunho", "draft"), ("Gerenciar rascunhos", "drafts"), ("Nova nota de tarefa", "task-note-new"), ("Salvar como nota de tarefa…", "task-note-save-as"), ("Abrir arquivo .manote…", "task-note-open") });
        items.Add(file);
        var taskNotes = new MenuItem { Header = "Nota de Tarefa (.manote)" };
        AddMenuItem(taskNotes.Items, "Nova nota de tarefa", () => NewTaskNote(), "Ctrl+Shift+N");
        AddMenuItem(taskNotes.Items, "Salvar como nota de tarefa…", () => SaveAsTaskNote(), "Ctrl+Alt+S");
        AddMenuItem(taskNotes.Items, "Abrir arquivo .manote…", () => OpenTaskNote(), "Ctrl+Alt+O");
        AddMenuItem(taskNotes.Items, "Lista de notas de tarefa…", () => TaskNotesListWindow.ShowManager(this));
        items.Add(taskNotes);
        var edit = new MenuItem { Header = "Edição do texto" };
        AddCommandGroup(edit.Items, new[] { ("Copiar", "copy"), ("Colar (rico em TXT)", "paste"), ("Colar sem estilos (Ctrl+Shift+V)", "paste-plain"), ("Converter para texto simples (TXT)", "convert-plain-text"), ("Colar do histórico (5)", "paste-history"), ("Recortar", "cut"), ("Desfazer", "undo"), ("Refazer", "redo"), ("Selecionar tudo", "select-all"), ("Excluir seleção", "delete"), ("Pesquisar", "find"), ("Substituir", "replace"), ("Formatar", "format"), ("Formatar Log em C# (C#LogTOJSON)", "format-log-csharp"), ("Formatar TXT em JSON (.json)", "format-txt-json"), ("Formatar TXT em Markdown (.md)", "format-txt-markdown"), ("Recolher blocos", "fold"), ("Expandir blocos", "unfold"), ("Mostrar numeração de linhas", "line-numbers"), ("Quebrar linhas", "wrap") });
        items.Add(edit);
        var searchTools = new MenuItem { Header = "Localizar e navegar" };
        AddCommandGroup(searchTools.Items, new[] { ("Localizar", "find"), ("Próxima ocorrência", "find-next"), ("Ocorrência anterior", "find-previous"), ("Substituir", "replace"), ("Ir para linha", "goto-line"), ("Início do documento", "document-start"), ("Fim do documento", "document-end") });
        items.Add(searchTools);
        var textTools = new MenuItem { Header = "Operações com linhas e texto" };
        AddCommandGroup(textTools.Items, new[] { ("Duplicar linha", "duplicate-line"), ("Excluir linha", "delete-line"), ("Maiúsculas", "uppercase"), ("Minúsculas", "lowercase"), ("camelCase", "camel"), ("PascalCase", "pascal"), ("snake_case", "snake"), ("kebab-case", "kebab"), ("CONSTANT_CASE", "constant"), ("Title Case", "title-case"), ("Remover linhas vazias", "trim-empty"), ("Remover espaços finais", "trim-lines"), ("Contar palavras", "word-count") });
        items.Add(textTools);
        var languages = new MenuItem { Header = "Linguagem / tipo de arquivo" };
        AddMenuItem(languages.Items, "Formatação e validação…", () => OpenLanguageOptions());
        AddMenuItem(languages.Items, "⚡ C#LogTOJSON: Formatar Log em C# (Object Initializers)", () => FormatLogToCSharp());
        AddMenuItem(languages.Items, "{ } C#LogTOJSON: Formatar TXT em JSON", () => FormatTxtToJson());
        AddMenuItem(languages.Items, "📝 TXTToMarkdown: Formatar TXT em Markdown (.md)", () => FormatTxtToMarkdown());
        foreach (var language in NoteLanguages.All.Select(item => item.Id))
        {
            var selected = language;
            AddMenuItem(languages.Items, selected, () => OpenLanguageOptions(selected));
        }
        items.Add(languages);
        var typography = new MenuItem { Header = "Fonte e estilo por tipo" };
        AddMenuItem(typography.Items, "Editor de texto rico (RTF)…", () => ExecuteEditorCommand("rich-text"));
        AddMenuItem(typography.Items, "Família da fonte...", () => OpenTypographyDialog("family"));
        AddMenuItem(typography.Items, "Peso da fonte...", () => OpenTypographyDialog("weight"));
        AddMenuItem(typography.Items, "Tamanho da fonte...", () => OpenTypographyDialog("size"));
        AddMenuItem(typography.Items, "Cor da fonte [por tipo]...", () => OpenTypographyDialog("color"));
        AddMenuItem(typography.Items, "Editar todos os atributos...", () => OpenTypographyDialog("all"));
        AddMenuItem(typography.Items, "Configurar tipografia…", AbrirConfiguracaoTipografica);
        AddMenuItem(typography.Items, "Usar tipografia anterior nesta linguagem", () => DefinirPerfilTipografico(SelectedLanguage, null));
        AddMenuItem(typography.Items, "Limpar estilos da seleção", ClearSelectionStyle);
        AddMenuItem(typography.Items, "Restaurar cores e tamanhos por tipo", ResetTypeStyles);
        items.Add(typography);
        AddMenuItem(typography.Items, "Fonte global: tamanho, peso e família...", OpenGlobalFontPanel);
        var navigation = new MenuItem { Header = "Exibição e blocos" };
        AddCommandGroup(navigation.Items, new[] { ("Números de linha", "line-numbers"), ("Quebra de linha", "wrap"), ("Recolher blocos", "fold"), ("Expandir blocos", "unfold"), ("Aumentar fonte global", "font-plus"), ("Diminuir fonte global", "font-minus") });
        items.Add(navigation);
        var indent = new MenuItem { Header = "Recuo e linhas vazias" };
        AddMenuItem(indent.Items, "Configurar recuo e linhas vazias...", OpenFormattingOptions);
        AddMenuItem(indent.Items, "2 espaços", () => ChooseIndent(2));
        AddMenuItem(indent.Items, "4 espaços", () => ChooseIndent(4));
        items.Add(indent);
        AddMenuItem(items, "Formatação avançada de linhas...", OpenFormattingOptions);
        var appearance = new MenuItem { Header = "Aparência da janela de texto" };
        AddEditorAppearanceMenu(appearance.Items);
        var opacity = new MenuItem { Header = "Opacidade da janela inteira" };
        foreach (var percent in new[] { 100, 90, 80, 70, 60, 50, 40 })
        {
            var selected = percent;
            AddMenuItem(opacity.Items, $"{selected}%", () => ChooseEditorOpacity(selected / 100.0));
        }
        appearance.Items.Add(opacity);
        items.Add(appearance);
        AddMenuItem(items, "Fechar editor de texto", () => Close());
    }

    private void AddCommandGroup(ItemCollection items, (string Label, string Command)[] commands)
    {
        foreach (var (label, command) in commands)
        {
            var selected = command;
            AddMenuItem(items, label, () => ExecuteEditorCommand(selected));
        }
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
            if (list.SelectedItem is not NoteDraft selectedDraft) return;
            DeleteDraft(selectedDraft);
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
        var search = new TextBox { Text = EditorTextBox.SelectedText.Length > 0 ? EditorTextBox.SelectedText : _lastSearch, Margin = new Thickness(0, 0, 0, 8), MinHeight = 27 };
        layout.Children.Add(search);
        TextBox? replacement = null;
        if (replace)
        {
            replacement = new TextBox { MinHeight = 27, Margin = new Thickness(0, 0, 0, 8) };
            layout.Children.Add(replacement);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var next = new Button { Content = "Próximo", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(4) };
        next.Click += (_, _) => { _lastSearch = search.Text; FindNext(search.Text); };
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

    private string _lastSearch = string.Empty;

    private void FindNext(string query)
    {
        _lastSearch = query;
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
