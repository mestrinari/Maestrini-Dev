using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using System.Windows.Threading;
using MaestriniDev.Services;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

// Keep the module entry point while hosting the new native notepad interface.
public partial class ConsoleWindow : Window
{
    private FoldingManager? _folding;
    private readonly DispatcherTimer _foldTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly CancellationTokenSource _lifetime = new();
    private bool _formatting;
    private string SelectedLanguage => (LanguageBox?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "TXT";
    private int IndentSize => IndentBox?.SelectedIndex == 1 ? 4 : 2;
    private string? _filePath;
    private bool _modified;
    private bool _loading;
    private Encoding _encoding = new UTF8Encoding(false);

    public ConsoleWindow()
    {
        InitializeComponent();
        _folding = FoldingManager.Install(EditorTextBox.TextArea);
        _foldTimer.Tick += (_, _) => { _foldTimer.Stop(); UpdateFoldings(); };
        EditorTextBox.TextArea.Caret.PositionChanged += (_, _) => UpdateStatus();
        EditorTextBox.Options.ConvertTabsToSpaces = true;
        EditorTextBox.Options.IndentationSize = IndentSize;
        var formatCommand = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(formatCommand, async (_, _) => await FormatDocumentAsync()));
        InputBindings.Add(new KeyBinding(formatCommand, Key.F, ModifierKeys.Control | ModifierKeys.Shift));
        Closed += (_, _) => { _lifetime.Cancel(); _foldTimer.Stop(); if (_folding != null) FoldingManager.Uninstall(_folding); };
        CommandBindings.Add(new CommandBinding(ApplicationCommands.New, (_, _) => NewDocument()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, (_, _) => OpenDocument()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => SaveDocument()));
        InputBindings.Add(new KeyBinding(ApplicationCommands.New, Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Open, Key.O, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        Closing += OnClosing;
        Loaded += (_, _) => EditorTextBox.Focus();
        UpdateStatus();
    }

    private void New_Click(object sender, RoutedEventArgs e) => NewDocument();
    private void Open_Click(object sender, RoutedEventArgs e) => OpenDocument();
    private void Save_Click(object sender, RoutedEventArgs e) => SaveDocument();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void NewDocument()
    {
        if (!ConfirmDiscard()) return;
        SetDocument("", null, new UTF8Encoding(false));
    }

    private void OpenDocument()
    {
        if (!ConfirmDiscard()) return;
        var dialog = new OpenFileDialog { Filter = "Arquivos de texto (*.txt)|*.txt|Todos os arquivos (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            using var reader = new StreamReader(dialog.FileName, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            SetDocument(text, dialog.FileName, reader.CurrentEncoding);
        }
        catch (Exception error) { ShowError("abrir", error); }
    }

    private bool SaveDocument()
    {
        var path = _filePath;
        if (path == null)
        {
            var dialog = new SaveFileDialog { Filter = $"Arquivo {SelectedLanguage}|*.{SelectedLanguage.ToLowerInvariant()}|Todos os arquivos (*.*)|*.*", DefaultExt = "." + SelectedLanguage.ToLowerInvariant(), AddExtension = true, FileName = "Anotações." + SelectedLanguage.ToLowerInvariant() };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }
        string? temporary = null;
        try
        {
            // Write alongside the destination before replacing it to avoid truncating the original on a failed write.
            temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            File.WriteAllText(temporary, EditorTextBox.Text, _encoding);
            File.Move(temporary, path, overwrite: true);
            _filePath = path;
            _modified = false;
            UpdateStatus();
            return true;
        }
        catch (Exception error) { ShowError("salvar", error); return false; }
        finally
        {
            if (temporary != null)
            {
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private void SetDocument(string text, string? path, Encoding encoding)
    {
        _loading = true;
        try
        {
            EditorTextBox.Text = text;
            EditorTextBox.Document.UndoStack.ClearAll();
            EditorTextBox.CaretOffset = 0;
            _filePath = path;
            var extension = Path.GetExtension(path ?? "").TrimStart('.').ToUpperInvariant();
            LanguageBox.SelectedIndex = extension switch { "JSON" => 1, "TSX" or "TS" => 2, "CSS" => 3, "CS" => 4, _ => 0 };
            _encoding = encoding;
            _modified = false;
        }
        finally { _loading = false; }
        UpdateStatus();
        EditorTextBox.Focus();
    }

    private bool ConfirmDiscard()
    {
        if (!_modified) return true;
        var choice = MessageBox.Show(this, "Deseja salvar as alterações antes de continuar?", "Bloco de Notas", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && SaveDocument());
    }

    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = !ConfirmDiscard();

    private void ToggleWordWrap_Click(object sender, RoutedEventArgs e)
    {
        var wrap = sender is MenuItem { IsChecked: true };
        EditorTextBox.WordWrap = wrap;
        EditorTextBox.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        UpdateStatus();
    }

    private void EditorTextBox_TextChanged(object? sender, EventArgs e)
    {
        if (!_loading) _modified = true;
        _foldTimer.Stop(); _foldTimer.Start();
        UpdateStatus();
    }
    private void EditorTextBox_SelectionChanged(object sender, RoutedEventArgs e) => UpdateStatus();

    private void UpdateStatus()
    {
        if (EditorTextBox == null || StatusPositionText == null || StatusLengthText == null) return;
        var text = EditorTextBox.Text;
        var caret = EditorTextBox.CaretOffset;
        var line = 1;
        var start = 0;
        for (var index = 0; index < caret; index++)
        {
            if (text[index] == '\n') { line++; start = index + 1; }
            else if (text[index] == '\r' && (index + 1 >= text.Length || text[index + 1] != '\n')) { line++; start = index + 1; }
        }
        StatusPositionText.Text = $"Ln {line}, Col {caret - start + 1}";
        StatusLengthText.Text = $"{text.Length:N0} caracteres";
        Title = $"{(_modified ? "* " : "")}{(_filePath == null ? "Sem título" : Path.GetFileName(_filePath))} — Maestrini Dev · Bloco de Notas";
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EditorTextBox == null) return;
        EditorTextBox.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition(SelectedLanguage switch { "CS" => "C#", "TSX" => "JavaScript", "JSON" => "JavaScript", "CSS" => "CSS", _ => "" });
        UpdateFoldings();
    }
    private void Indent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EditorTextBox != null) EditorTextBox.Options.IndentationSize = IndentSize;
    }
    private async void Format_Click(object sender, RoutedEventArgs e) => await FormatDocumentAsync();
    private async Task FormatDocumentAsync()
    {
        if (_formatting) return;
        _formatting = true; FormatButton.IsEnabled = false;
        var original = EditorTextBox.Text;
        var language = SelectedLanguage;
        var version = EditorTextBox.Document.Version;
        try
        {
            var formatted = await NoteFormatter.FormatAsync(original, language, IndentSize, _lifetime.Token);
            if (_lifetime.IsCancellationRequested) return;
            if (version != EditorTextBox.Document.Version || language != SelectedLanguage) { MessageBox.Show(this, "O texto ou tipo mudou durante a formatação. Formate novamente."); return; }
            var caret = EditorTextBox.CaretOffset;
            using (EditorTextBox.Document.RunUpdate()) EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, formatted);
            EditorTextBox.CaretOffset = Math.Min(caret, formatted.Length);
            UpdateFoldings();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_lifetime.IsCancellationRequested) ShowError("formatar", error); }
        finally { _formatting = false; if (!_lifetime.IsCancellationRequested) FormatButton.IsEnabled = true; }
    }
    private void UpdateFoldings()
    {
        if (_folding == null) return;
        // Indentation-based folds work for nested JSX, braces and plain text outlines.
        var document = EditorTextBox.Document;
        var folds = new List<NewFolding>();
        var stack = new Stack<(int Indent, int Start)>();
        int previousIndent = -1, previousEnd = 0, lastEnd = 0;
        foreach (var line in document.Lines)
        {
            var text = document.GetText(line);
            if (string.IsNullOrWhiteSpace(text)) continue;
            var indent = text.TakeWhile(char.IsWhiteSpace).Sum(c => c == '\t' ? IndentSize : 1);
            while (stack.Count > 0 && indent <= stack.Peek().Indent)
            {
                var block = stack.Pop();
                if (lastEnd > block.Start) folds.Add(new NewFolding(block.Start, lastEnd) { Name = " … " });
            }
            if (previousIndent >= 0 && indent > previousIndent) stack.Push((previousIndent, previousEnd));
            previousIndent = indent; previousEnd = line.EndOffset; lastEnd = line.EndOffset;
        }
        while (stack.Count > 0) { var block = stack.Pop(); if (lastEnd > block.Start) folds.Add(new NewFolding(block.Start, lastEnd) { Name = " … " }); }
        _folding.UpdateFoldings(folds.OrderBy(f => f.StartOffset), -1);
    }
    private void Fold_Click(object sender, RoutedEventArgs e) { UpdateFoldings(); if (_folding != null) foreach (var fold in _folding.AllFoldings) fold.IsFolded = true; }
    private void Unfold_Click(object sender, RoutedEventArgs e) { if (_folding != null) foreach (var fold in _folding.AllFoldings) fold.IsFolded = false; }

    private void ShowError(string action, Exception error) => MessageBox.Show(this, $"Não foi possível {action} o arquivo.\n{error.Message}", "Bloco de Notas", MessageBoxButton.OK, MessageBoxImage.Error);
}
