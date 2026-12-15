using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using System.Windows.Threading;
using MaestriniDev.Services;
using MaestriniDev.Windows.TaskNotes;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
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
    private bool _isRichTextMode;
    private bool _forcePlainPaste;
    private bool _syncingRich;
    private bool _isClosed;
    private long _richDocumentRevision;
    public bool IsRichTextMode => _isRichTextMode;
    public string DocumentText
    {
        get => _isRichTextMode ? RichClipboardPaste.ExtractPlainText(RichEditorBox.Document) : EditorTextBox.Text;
        set
        {
            if (_isRichTextMode)
                ExitRichTextMode(syncTextToAvalon: false);
            EditorTextBox.Text = value;
        }
    }
    public string CurrentLanguage => SelectedLanguage;
    private string SelectedLanguage => (LanguageBox?.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "TXT";
    private int IndentSize => _customIndentSize;
    private int _customIndentSize = 2;
    private string? _filePath;
    private string? _fileVersion;
    private readonly NoteFileStore _fileStore = new();
    private bool _modified;
    private bool _loading;
    private Encoding _encoding = new UTF8Encoding(false);
    private readonly NoteDraftStore _draftStore = new();
    private NoteDraft? _activeDraft;
    private Guid? _draftId => _activeDraft?.Id;
    private bool _selectingDraft;
    private static readonly List<ConsoleWindow> OpenEditors = new();
    private static EditorCubeWindow? _sharedEditorCube;
    internal static IReadOnlyList<ConsoleWindow> AvailableEditors => OpenEditors.ToArray();
    internal event EventHandler? EditorIdentityChanged;
    private string? _lastEditorDisplayName;
    public string EditorDisplayName => $"{(string.IsNullOrEmpty(_filePath) ? _draftId.HasValue ? "Rascunho" : "Sem título" : Path.GetFileName(_filePath))} — Editor {EditorNumber}";
    private static int _nextEditorNumber;
    internal int EditorNumber { get; } = ++_nextEditorNumber;

    internal static event EventHandler? EditorListChanged;

    public ConsoleWindow()
    {
        InitializeComponent();
        foreach (var language in NoteLanguages.All)
            LanguageBox.Items.Add(new ComboBoxItem { Content = language.Id, ToolTip = language.Description });
        LanguageBox.SelectedIndex = 0;
        OpenEditors.Add(this);
        EditorListChanged?.Invoke(null, EventArgs.Empty);
        _folding = FoldingManager.Install(EditorTextBox.TextArea);
        _foldTimer.Tick += (_, _) => { _foldTimer.Stop(); UpdateFoldings(); };
        EditorTextBox.TextArea.Caret.PositionChanged += (_, _) => UpdateStatus();
        EditorTextBox.Options.ConvertTabsToSpaces = true;
        PlainTextPaste.PreserveLayout(EditorTextBox.TextArea, () => SelectedLanguage == "TXT");
        DataObject.AddPastingHandler(RichEditorBox, RichEditorBox_OnPasting);
        EditorTextBox.Options.IndentationSize = IndentSize;
        var formatCommand = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(formatCommand, async (_, _) => await FormatDocumentAsync()));
        InputBindings.Add(new KeyBinding(formatCommand, Key.F, ModifierKeys.Control | ModifierKeys.Shift));
        Closed += (_, _) => { _isClosed = true; EncerrarIntegradorTipografico(); EncerrarTipografiaEspecializada(); _lifetime.Cancel(); _foldTimer.Stop(); if (_folding != null) FoldingManager.Uninstall(_folding); OpenEditors.Remove(this); EditorListChanged?.Invoke(null, EventArgs.Empty); if (OpenEditors.Count == 0 && _sharedEditorCube is { IsLoaded: true }) _sharedEditorCube.Close(); };
        CommandBindings.Add(new CommandBinding(ApplicationCommands.New, (_, _) => NewDocument()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, (_, _) => OpenDocument()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => SaveCurrentDocument()));
        InputBindings.Add(new KeyBinding(ApplicationCommands.New, Key.N, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Open, Key.O, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.Save, Key.S, ModifierKeys.Control));
        var draftCommand = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(draftCommand, (_, _) => SaveDraft()));
        InputBindings.Add(new KeyBinding(draftCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift));
        var newTaskNoteCommand = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(newTaskNoteCommand, (_, _) => NewTaskNote()));
        InputBindings.Add(new KeyBinding(newTaskNoteCommand, Key.N, ModifierKeys.Control | ModifierKeys.Shift));
        var saveAsTaskNoteCommand = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(saveAsTaskNoteCommand, (_, _) => SaveAsTaskNote()));
        InputBindings.Add(new KeyBinding(saveAsTaskNoteCommand, Key.S, ModifierKeys.Control | ModifierKeys.Alt));
        var openTaskNoteCommand = new RoutedCommand();
        CommandBindings.Add(new CommandBinding(openTaskNoteCommand, (_, _) => OpenTaskNote()));
        InputBindings.Add(new KeyBinding(openTaskNoteCommand, Key.O, ModifierKeys.Control | ModifierKeys.Alt));
        Closing += OnClosing;
        Loaded += (_, _) => { Topmost = true; InitializeAdvancedTypography(); RefreshEditorBackground(); BuildEditorContextMenu(); EditorTextBox.Focus(); };
        Loaded += (_, _) => CarregarPadraoDaLinguagemAtual();
        UpdateStatus();
        RefreshDrafts();
    }

    private void New_Click(object sender, RoutedEventArgs e) => NewDocument();
    private void Open_Click(object sender, RoutedEventArgs e) => OpenDocument();
    private void Save_Click(object sender, RoutedEventArgs e) => SaveCurrentDocument();
    private void SaveAs_Click(object sender, RoutedEventArgs e) => SaveDocument(saveAs: true);
    private bool SaveCurrentDocument() => _draftId != null ? SaveDraft() : SaveDocument();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void SaveDraft_Click(object sender, RoutedEventArgs e) => SaveDraft();

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_isRichTextMode) { RichEditorBox.Undo(); RichEditorBox.Focus(); }
        else { EditorTextBox.Undo(); EditorTextBox.Focus(); }
    }

    private void Redo_Click(object sender, RoutedEventArgs e)
    {
        if (_isRichTextMode) { RichEditorBox.Redo(); RichEditorBox.Focus(); }
        else { EditorTextBox.Redo(); EditorTextBox.Focus(); }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_isRichTextMode) { RichEditorBox.SelectAll(); RichEditorBox.Focus(); }
        else { EditorTextBox.SelectAll(); EditorTextBox.Focus(); }
    }

    private bool SaveDraft()
    {
        try
        {
            NoteDraft SaveSnapshot(NoteDraft? expected)
            {
                var text = DocumentText;
                var rtf = _isRichTextMode ? RichClipboardPaste.SaveRtfBase64(RichEditorBox.Document) : null;
                return _draftStore.Save(expected, text, SelectedLanguage, IndentSize, rtf);
            }

            try { _activeDraft = SaveSnapshot(_activeDraft); }
            catch (NoteDraftConflictException error)
            {
                if (MessageBox.Show(this, error.Message + "\nSalvar a edição atual como uma cópia independente?",
                    "Conflito no rascunho", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                    return false;
                _activeDraft = SaveSnapshot(null);
            }
            _filePath = null;
            _fileVersion = null;
            _modified = false;
            RefreshDrafts();
            UpdateStatus();
            return true;
        }
        catch (Exception error) { ShowError("salvar o rascunho local", error); return false; }
    }

    private void RefreshDrafts()
    {
        _selectingDraft = true;
        try
        {
            var (drafts, unreadable) = _draftStore.Load();
            DraftsList.ItemsSource = drafts;
            DraftsList.SelectedItem = drafts.FirstOrDefault(x => x.Id == _draftId);
            DeleteDraftButton.IsEnabled = DraftsList.SelectedItem != null;
            DraftStatus.Text = unreadable > 0 ? $"{drafts.Length} notas · {unreadable} arquivos não puderam ser lidos (preservados)."
                : drafts.Length == 0 ? "Nenhum rascunho. Use Salvar rascunho local." : $"{drafts.Length} rascunho(s) · salvamento manual";
            DraftStatus.ToolTip = _draftStore.DirectoryPath;
        }
        catch (Exception error) { DraftStatus.Text = "Não foi possível carregar os rascunhos: " + error.Message; }
        finally { _selectingDraft = false; }
    }

    private void Draft_Selected(object sender, SelectionChangedEventArgs e)
    {
        if (_selectingDraft || DraftsList.SelectedItem is not NoteDraft draft || draft.Id == _draftId) return;
        if (!ConfirmDiscard()) { RefreshDrafts(); return; }
        SetDocument(draft.Text, null, new UTF8Encoding(false));
        _loading = true;
        try
        {
            _activeDraft = draft;
            ChooseLanguage(draft.Language);
            ChooseIndent(draft.IndentSize);
            if (!string.IsNullOrWhiteSpace(draft.Rtf) && SelectedLanguage == "TXT")
            {
                try
                {
                    EnterRichTextModeFromRtfBase64(draft.Rtf);
                    _modified = false;
                }
                catch
                {
                    // Preserva o texto simples caso o RTF do rascunho esteja corrompido.
                }
            }
        }
        finally { _loading = false; }
        RefreshDrafts();
        UpdateStatus();
    }

    private void DeleteDraft_Click(object sender, RoutedEventArgs e)
    {
        if (DraftsList.SelectedItem is not NoteDraft draft) return;
        DeleteDraft(draft);
    }

    private void DeleteDraft(NoteDraft draft)
    {
        if (MessageBox.Show(this, $"Excluir o rascunho local “{draft.Title}”? O texto aberto continuará no editor.",
            "Rascunhos locais", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            _draftStore.Delete(_activeDraft is { } active && active.Id == draft.Id ? active : draft);
            if (_draftId == draft.Id) { _activeDraft = null; _modified = true; }
            RefreshDrafts();
            UpdateStatus();
        }
        catch (Exception error) { ShowError("excluir o rascunho", error); }
    }

    private void NewDocument()
    {
        var newWindow = new ConsoleWindow
        {
            Left = Math.Min(SystemParameters.WorkArea.Right - 360, Left + 35),
            Top = Math.Min(SystemParameters.WorkArea.Bottom - 220, Top + 35)
        };
        newWindow.Show();
        _sharedEditorCube?.SelectEditor(newWindow);
    }

    internal string? CurrentFilePath => _filePath;
    internal bool IsEmptyUntitled => !_modified && string.IsNullOrEmpty(_filePath) && _draftId == null && string.IsNullOrEmpty(DocumentText);

    private void OpenDocument()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Arquivos de código, texto e notas|*.txt;*.md;*.rtf;*.manote;*.cs;*.js;*.jsx;*.json;*.ts;*.tsx;*.css|Texto Rico (*.rtf)|*.rtf|Nota de Tarefa (*.manote)|*.manote|Todos os arquivos (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != true) return;
        OpenFileFromPath(dialog.FileName, confirmDiscard: true);
    }

    public bool OpenFileFromPath(string path, bool confirmDiscard = true)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            ShowError("abrir", new FileNotFoundException("Arquivo não encontrado.", path));
            return false;
        }
        if (Path.GetExtension(path).Equals(TaskNoteStore.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                OpenTaskNoteFile(path);
                return true;
            }
            catch (Exception error)
            {
                ShowError("abrir a nota de tarefa", error);
                return false;
            }
        }
        if (confirmDiscard && !ConfirmDiscard()) return false;
        try
        {
            var snapshot = NoteFileStore.Read(path);
            using var stream = new MemoryStream(snapshot.Bytes, writable: false);
            if (Path.GetExtension(path).Equals(".rtf", StringComparison.OrdinalIgnoreCase))
            {
                _loading = true;
                try
                {
                    var doc = new FlowDocument();
                    new TextRange(doc.ContentStart, doc.ContentEnd).Load(stream, DataFormats.Rtf);
                    RichClipboardPaste.EnsureReadableContrast(doc, _editorBackgroundColor);
                    _syncingRich = true;
                    try { RichEditorBox.Document = doc; }
                    finally { _syncingRich = false; }
                    _isRichTextMode = true;
                    EditorTextBox.Visibility = Visibility.Collapsed;
                    RichEditorBox.Visibility = Visibility.Visible;
                    _filePath = path;
                    _fileVersion = snapshot.Version;
                    _activeDraft = null;
                    ChooseLanguage("TXT");
                    _encoding = new UTF8Encoding(false);
                    _modified = false;
                }
                finally { _loading = false; }
                UpdateStatus();
                RefreshDrafts();
                RichEditorBox.Focus();
                return true;
            }

            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            SetDocument(text, path, reader.CurrentEncoding, snapshot.Version);
            return true;
        }
        catch (Exception error)
        {
            ShowError("abrir", error);
            return false;
        }
    }

    public TaskNoteWindow NewTaskNote(TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null) =>
        TaskNoteWindow.OpenNew(store, preferencesStore);

    public TaskNoteWindow OpenTaskNoteFile(string path, TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null) =>
        TaskNoteWindow.OpenFromFile(path, store, preferencesStore);

    public TaskNoteWindow? OpenTaskNote(TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null)
    {
        var actualStore = store ?? new TaskNoteStore();
        var dialog = new OpenFileDialog
        {
            Title = "Abrir Nota de Tarefa (.manote)",
            Filter = "Nota de Tarefa (*.manote)|*.manote|Todos os arquivos (*.*)|*.*",
            DefaultExt = TaskNoteStore.FileExtension,
            InitialDirectory = Directory.Exists(actualStore.DirectoryPath) ? actualStore.DirectoryPath : null
        };
        if (dialog.ShowDialog(this) != true) return null;
        try
        {
            return OpenTaskNoteFile(dialog.FileName, actualStore, preferencesStore);
        }
        catch (Exception error)
        {
            ShowError("abrir a nota de tarefa", error);
            return null;
        }
    }

    /// <summary>
    /// Converts the current text document into a TaskNoteSession preserving 100% of the text inside Notes
    /// and keeping Checklist empty.
    /// </summary>
    public TaskNoteSession ConvertCurrentDocumentToTaskNoteSession(string? savePath = null, TaskNoteStore? store = null)
    {
        var suggestedTitle = !string.IsNullOrWhiteSpace(_filePath)
            ? Path.GetFileNameWithoutExtension(_filePath)
            : null;
        var notesRtf = _isRichTextMode ? RichClipboardPaste.SaveRtfBase64(RichEditorBox.Document) : null;
        var session = TaskNoteSession.CreateFromTextDocument(store, suggestedTitle, DocumentText, notesRtf);
        if (!string.IsNullOrWhiteSpace(savePath))
        {
            session.Save(savePath, forceOverwrite: true, source: this);
        }
        return session;
    }

    public TaskNoteWindow? SaveAsTaskNote(string? destinationPath = null, TaskNoteStore? store = null, TaskNotePreferencesStore? preferencesStore = null)
    {
        var actualStore = store ?? new TaskNoteStore();
        var targetPath = destinationPath;
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            var baseName = !string.IsNullOrWhiteSpace(_filePath)
                ? Path.GetFileNameWithoutExtension(_filePath)
                : "Nota de Tarefa";
            var dialog = new SaveFileDialog
            {
                Title = "Salvar como Nota de Tarefa (.manote)",
                Filter = "Nota de Tarefa (*.manote)|*.manote|Todos os arquivos (*.*)|*.*",
                DefaultExt = TaskNoteStore.FileExtension,
                AddExtension = true,
                FileName = baseName + TaskNoteStore.FileExtension,
                InitialDirectory = !string.IsNullOrWhiteSpace(_filePath)
                    ? Path.GetDirectoryName(_filePath)
                    : (Directory.Exists(actualStore.DirectoryPath) ? actualStore.DirectoryPath : null)
            };
            if (dialog.ShowDialog(this) != true) return null;
            targetPath = dialog.FileName;
        }

        try
        {
            var session = ConvertCurrentDocumentToTaskNoteSession(targetPath, actualStore);
            var window = new TaskNoteWindow(session, preferencesStore);
            window.Show();
            window.Activate();
            return window;
        }
        catch (Exception error)
        {
            ShowError("salvar como nota de tarefa", error);
            return null;
        }
    }

    private bool SaveDocument(bool saveAs = false)
    {
        var path = saveAs ? null : _filePath;
        if (path == null)
        {
            var filter = _isRichTextMode
                ? "Texto Rico (*.rtf)|*.rtf|Arquivo TXT|*.txt|Todos os arquivos (*.*)|*.*"
                : $"Arquivo {SelectedLanguage}|*.{ExtensionForLanguage(SelectedLanguage)}|Todos os arquivos (*.*)|*.*";
            var defaultExt = _isRichTextMode ? ".rtf" : "." + ExtensionForLanguage(SelectedLanguage);
            var defaultName = _isRichTextMode ? "Anotações.rtf" : "Anotações." + ExtensionForLanguage(SelectedLanguage);
            var dialog = new SaveFileDialog { Filter = filter, DefaultExt = defaultExt, AddExtension = true, FileName = defaultName };
            if (dialog.ShowDialog(this) != true) return false;
            path = dialog.FileName;
        }
        try
        {
            var expectedVersion = _filePath is not null
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_filePath), StringComparison.OrdinalIgnoreCase)
                ? _fileVersion : NoteFileStore.GetVersion(path);
            var savedVersion = _fileStore.Save(path, expectedVersion, stream =>
            {
                if (_isRichTextMode && Path.GetExtension(path).Equals(".rtf", StringComparison.OrdinalIgnoreCase))
                {
                    new TextRange(RichEditorBox.Document.ContentStart, RichEditorBox.Document.ContentEnd).Save(stream, DataFormats.Rtf);
                }
                else
                {
                    using var writer = new StreamWriter(stream, _encoding, leaveOpen: true);
                    writer.Write(DocumentText);
                }
            });
            _filePath = path;
            _fileVersion = savedVersion;
            _activeDraft = null;
            _modified = false;
            RefreshDrafts();
            UpdateStatus();
            return true;
        }
        catch (Exception error) { ShowError("salvar", error); return false; }
    }

    private void SetDocument(string text, string? path, Encoding encoding, string? fileVersion = null)
    {
        if (_isRichTextMode)
            ExitRichTextMode(syncTextToAvalon: false);
        _loading = true;
        try
        {
            EditorTextBox.Text = text;
            EditorTextBox.Document.UndoStack.ClearAll();
            EditorTextBox.CaretOffset = 0;
            _filePath = path;
            _fileVersion = fileVersion;
            _activeDraft = null;
            ChooseLanguage(NoteLanguages.FromPath(path).Id);
            _encoding = encoding;
            _modified = false;
        }
        finally { _loading = false; }
        UpdateStatus();
        RefreshDrafts();
        EditorTextBox.Focus();
    }

    private bool ConfirmDiscard()
    {
        if (!_modified || !IsLoaded) return true;
        var choice = MessageBox.Show(this, "Deseja salvar as alterações antes de continuar?", "Bloco de Notas", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return choice == MessageBoxResult.No || (choice == MessageBoxResult.Yes && SaveCurrentDocument());
    }

    private void OnClosing(object? sender, CancelEventArgs e) => e.Cancel = !ConfirmDiscard();

    internal Task<bool> RequestCloseAsync()
    {
        if (_isClosed) return Task.FromResult(true);
        Close();
        return Task.FromResult(_isClosed);
    }

    private void ToggleWordWrap_Click(object sender, RoutedEventArgs e)
    {
        var wrap = sender is MenuItem { IsChecked: true };
        EditorTextBox.WordWrap = wrap;
        EditorTextBox.HorizontalScrollBarVisibility = wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        UpdateStatus();
    }

    private void EditorTextBox_TextChanged(object? sender, EventArgs e)
    {
        FecharLeituraMarkdown();
        SolicitarTipografiaEspecializada();
        if (!_loading) _modified = true;
        _foldTimer.Stop(); _foldTimer.Start();
        UpdateStatus();
    }
    private void EditorTextBox_SelectionChanged(object sender, RoutedEventArgs e) => UpdateStatus();

    private void UpdateStatus()
    {
        if (EditorTextBox == null || StatusPositionText == null || StatusLengthText == null) return;
        if (_isRichTextMode)
        {
            StatusPositionText.Text = "Texto rico";
            var richLength = RichClipboardPaste.ExtractPlainText(RichEditorBox.Document).Length;
            StatusLengthText.Text = $"{richLength:N0} caracteres";
        }
        else
        {
            var caret = EditorTextBox.TextArea.Caret;
            StatusPositionText.Text = $"Ln {caret.Line}, Col {caret.Column}";
            StatusLengthText.Text = $"{EditorTextBox.Document.TextLength:N0} caracteres";
        }
        if (_lastEditorDisplayName != EditorDisplayName)
        {
            _lastEditorDisplayName = EditorDisplayName;
            EditorIdentityChanged?.Invoke(this, EventArgs.Empty);
        }
        Title = $"{(_modified ? "* " : "")}{(_draftId != null ? "Rascunho local" : _filePath == null ? "Sem título" : Path.GetFileName(_filePath))} — Maestrini Dev · Editor";
        var modeLabel = _isRichTextMode ? $"{SelectedLanguage} (Rico)" : SelectedLanguage;
        if (CompactTitle != null) CompactTitle.Text = $"{(_modified ? "● " : "")}{(_filePath == null ? "Editor de texto" : Path.GetFileName(_filePath))} · {modeLabel} · clique direito para opções";
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EditorTextBox == null) return;
        FecharLeituraMarkdown();
        if (MarkdownReadingButton != null)
            MarkdownReadingButton.Visibility = PodeLerMarkdown ? Visibility.Visible : Visibility.Collapsed;
        if (_isRichTextMode && SelectedLanguage != "TXT")
            ExitRichTextMode(syncTextToAvalon: true);
        if (!_loading && _draftId != null) { _modified = true; UpdateStatus(); }
        var highlighting = NoteLanguages.Get(SelectedLanguage).Highlighting;
        EditorTextBox.SyntaxHighlighting = highlighting == null ? null : HighlightingManager.Instance.GetDefinition(highlighting);
        AtualizarTipografiaDoEditor();
        if (IsLoaded) CarregarPadraoDaLinguagemAtual();
        UpdateFoldings();
    }
    private void Indent_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EditorTextBox != null) EditorTextBox.Options.IndentationSize = IndentSize;
        if (!_loading && _draftId != null) { _modified = true; UpdateStatus(); }
    }
    private async void Format_Click(object sender, RoutedEventArgs e) => await FormatDocumentAsync();
    private void FormatLogToCSharp_Click(object sender, RoutedEventArgs e) => FormatLogToCSharp();
    private void FormatTxtToJson_Click(object sender, RoutedEventArgs e) => FormatTxtToJson();
    private void FormatTxtToMarkdown_Click(object sender, RoutedEventArgs e) => FormatTxtToMarkdown();
    private void AlignTables_Click(object sender, RoutedEventArgs e) => ApplyPlainTextTransform(NoteFormatter.FormatTxtTables);
    private void CleanTxt_Click(object sender, RoutedEventArgs e) => ApplyPlainTextTransform(NoteFormatter.CleanTxt);

    private void PasteHtmlRich_Click(object sender, RoutedEventArgs e)
    {
        var data = RichClipboardPaste.TryGetClipboardDataObject();
        if (data is not null) PasteHtmlRich(data);
    }

    internal bool PasteHtmlRich(IDataObject data)
    {
        if (_isRichTextMode)
        {
            var pasted = RichClipboardPaste.PasteRich(RichEditorBox, data, _editorBackgroundColor);
            if (pasted)
            {
                _modified = true;
                UpdateStatus();
            }
            RichEditorBox.Focus();
            return pasted;
        }

        if (SelectedLanguage == "TXT" && TryPromoteToRichPaste(data))
            return true;

        var pastedPlain = TryPasteDataObject(data, forcePlain: false);
        if (pastedPlain)
        {
            _modified = true;
            UpdateStatus();
        }
        EditorTextBox.Focus();
        return pastedPlain;
    }

    private void ApplyPlainTextTransform(Func<string, string> transform)
    {
        if (_isRichTextMode) ExitRichTextMode(syncTextToAvalon: true);
        var formatted = transform(EditorTextBox.Text);
        var caret = EditorTextBox.CaretOffset;
        using (EditorTextBox.Document.RunUpdate())
            EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, formatted);
        EditorTextBox.CaretOffset = Math.Min(caret, formatted.Length);
        UpdateFoldings();
        UpdateStatus();
        EditorTextBox.Focus();
    }
    public int FoldingCount => _folding?.AllFoldings.Count() ?? 0;

    public string FormatLogToCSharp()
    {
        try
        {
            if (_isRichTextMode) ExitRichTextMode(syncTextToAvalon: true);
            var original = EditorTextBox.Text;
            var formatted = CSharpLogFormatter.FormatToCSharp(original);
            ChooseLanguage("C#LogTOJSON");
            ChooseIndent(4);
            var caret = EditorTextBox.CaretOffset;
            using (EditorTextBox.Document.RunUpdate())
            {
                EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, formatted);
            }
            EditorTextBox.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("C#");
            EnsureTypographyTransformerLast();
            EditorTextBox.CaretOffset = Math.Min(caret, formatted.Length);
            UpdateFoldings();
            UpdateStatus();
            return formatted;
        }
        catch (Exception error)
        {
            ShowError("formatar o log em C#", error);
            return EditorTextBox.Text;
        }
    }

    public string FormatTxtToJson()
    {
        try
        {
            if (_isRichTextMode) ExitRichTextMode(syncTextToAvalon: true);
            var original = EditorTextBox.Text;
            var formatted = CSharpLogFormatter.FormatToJson(original);
            ChooseLanguage("C#LogTOJSON");
            var caret = EditorTextBox.CaretOffset;
            using (EditorTextBox.Document.RunUpdate())
            {
                EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, formatted);
            }
            EditorTextBox.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("JavaScript");
            EnsureTypographyTransformerLast();
            EditorTextBox.CaretOffset = Math.Min(caret, formatted.Length);
            UpdateFoldings();
            UpdateStatus();
            return formatted;
        }
        catch (Exception error)
        {
            ShowError("converter o texto/log em JSON", error);
            return EditorTextBox.Text;
        }
    }

    public string FormatTxtToMarkdown()
    {
        try
        {
            if (_isRichTextMode) ExitRichTextMode(syncTextToAvalon: true);
            var original = EditorTextBox.Text;
            var formatted = TxtToMarkdownFormatter.FormatToMarkdown(original);
            ChooseLanguage("TXTToMarkdown");
            ChooseIndent(2);
            var caret = EditorTextBox.CaretOffset;
            using (EditorTextBox.Document.RunUpdate())
            {
                EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, formatted);
            }
            EditorTextBox.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("MarkDown");
            EnsureTypographyTransformerLast();
            EditorTextBox.CaretOffset = Math.Min(caret, formatted.Length);
            UpdateFoldings();
            UpdateStatus();
            return formatted;
        }
        catch (Exception error)
        {
            ShowError("converter o texto em Markdown", error);
            return EditorTextBox.Text;
        }
    }

    private async Task FormatDocumentAsync()
    {
        if (_formatting) return;
        try
        {
            if (!await FormatCurrentDocumentAsync(NoteFormatter.FormatAsync) && !_lifetime.IsCancellationRequested)
                MessageBox.Show(this, "O documento ou as opções mudaram durante a formatação. Formate novamente.");
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (!_lifetime.IsCancellationRequested) ShowError("formatar", error); }
    }

    internal async Task<bool> FormatCurrentDocumentAsync(Func<string, string, int, CancellationToken, Task<string>> format)
    {
        if (_formatting || _lifetime.IsCancellationRequested) return false;
        _formatting = true;
        FormatButton.IsEnabled = false;
        try
        {
            var richDocument = _isRichTextMode ? RichEditorBox.Document : null;
            var richRevision = _richDocumentRevision;
            var original = DocumentText;
            var language = SelectedLanguage;
            var indent = IndentSize;
            var version = EditorTextBox.Document.Version;
            var formatted = await format(original, NormalizeFormatterLanguage(language), indent, _lifetime.Token);
            if (_lifetime.IsCancellationRequested || language != SelectedLanguage || indent != IndentSize
                || version != EditorTextBox.Document.Version
                || !ReferenceEquals(richDocument, _isRichTextMode ? RichEditorBox.Document : null)
                || (richDocument is not null && richRevision != _richDocumentRevision))
                return false;

            if (richDocument is not null) ExitRichTextMode(syncTextToAvalon: true);
            var caret = EditorTextBox.CaretOffset;
            using (EditorTextBox.Document.RunUpdate()) EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, formatted);
            EditorTextBox.CaretOffset = Math.Min(caret, formatted.Length);
            UpdateFoldings();
            return true;
        }
        finally
        {
            _formatting = false;
            if (!_lifetime.IsCancellationRequested) FormatButton.IsEnabled = true;
        }
    }
    private void UpdateFoldings()
    {
        if (_folding == null) return;
        var document = EditorTextBox.Document;
        var folds = new List<NewFolding>();

        if (SelectedLanguage is "Markdown" or "TXTToMarkdown")
        {
            BuildMarkdownFoldings(document, folds);
        }
        else
        {
            // Indentation-based folds work for nested JSX, braces and plain text outlines.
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
        }

        _folding.UpdateFoldings(folds.OrderBy(f => f.StartOffset).ThenByDescending(f => f.EndOffset), -1);
    }

    private static void BuildMarkdownFoldings(ICSharpCode.AvalonEdit.Document.TextDocument document, List<NewFolding> folds)
    {
        int? h1Start = null;
        int? h2Start = null;
        int? h3Start = null;
        int? codeFenceStart = null;
        int? tableStart = null;
        int tableRowCount = 0;
        int lastContentLineEnd = 0;

        void CloseTable(int endOffset)
        {
            if (tableStart.HasValue && tableRowCount >= 2 && endOffset > tableStart.Value)
                folds.Add(new NewFolding(tableStart.Value, endOffset) { Name = " ⊞ tabela … " });
            tableStart = null;
            tableRowCount = 0;
        }

        void CloseH3(int endOffset)
        {
            CloseTable(endOffset);
            if (h3Start.HasValue && endOffset > h3Start.Value)
                folds.Add(new NewFolding(h3Start.Value, endOffset) { Name = " ▾ subseção … " });
            h3Start = null;
        }

        void CloseH2(int endOffset)
        {
            CloseH3(endOffset);
            if (h2Start.HasValue && endOffset > h2Start.Value)
                folds.Add(new NewFolding(h2Start.Value, endOffset) { Name = " ▾ seção … " });
            h2Start = null;
        }

        void CloseH1Header(int endOffset)
        {
            if (h1Start.HasValue && endOffset > h1Start.Value)
                folds.Add(new NewFolding(h1Start.Value, endOffset) { Name = " ▾ cabeçalho … " });
            h1Start = null;
        }

        foreach (var line in document.Lines)
        {
            var rawText = document.GetText(line);
            var trimmed = rawText.Trim();

            // Inside fenced code block
            if (codeFenceStart.HasValue)
            {
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    if (line.EndOffset > codeFenceStart.Value)
                        folds.Add(new NewFolding(codeFenceStart.Value, line.EndOffset) { Name = " ⌨ código … " });
                    codeFenceStart = null;
                }
                lastContentLineEnd = line.EndOffset;
                continue;
            }

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                CloseTable(lastContentLineEnd);
                continue;
            }

            if (trimmed == "---")
            {
                CloseTable(lastContentLineEnd);
                CloseH1Header(lastContentLineEnd);
                CloseH2(lastContentLineEnd);
                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                CloseTable(lastContentLineEnd);
                codeFenceStart = line.EndOffset;
                lastContentLineEnd = line.EndOffset;
                continue;
            }

            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                CloseH1Header(lastContentLineEnd);
                CloseH2(lastContentLineEnd);
                h1Start = line.EndOffset;
                lastContentLineEnd = line.EndOffset;
                continue;
            }

            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                CloseH1Header(lastContentLineEnd);
                CloseH2(lastContentLineEnd);
                h2Start = line.EndOffset;
                lastContentLineEnd = line.EndOffset;
                continue;
            }

            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                CloseH3(lastContentLineEnd);
                h3Start = line.EndOffset;
                lastContentLineEnd = line.EndOffset;
                continue;
            }

            if (trimmed.StartsWith('|') && trimmed.EndsWith('|'))
            {
                if (!tableStart.HasValue)
                    tableStart = line.EndOffset;
                tableRowCount++;
                lastContentLineEnd = line.EndOffset;
                continue;
            }
            else
            {
                CloseTable(lastContentLineEnd);
            }

            lastContentLineEnd = line.EndOffset;
        }

        if (codeFenceStart.HasValue && lastContentLineEnd > codeFenceStart.Value)
            folds.Add(new NewFolding(codeFenceStart.Value, lastContentLineEnd) { Name = " ⌨ código … " });
        CloseH1Header(lastContentLineEnd);
        CloseH2(lastContentLineEnd);
    }
    private void Fold_Click(object sender, RoutedEventArgs e) { UpdateFoldings(); if (_folding != null) foreach (var fold in _folding.AllFoldings) fold.IsFolded = true; }
    private void Unfold_Click(object sender, RoutedEventArgs e) { if (_folding != null) foreach (var fold in _folding.AllFoldings) fold.IsFolded = false; }

    internal bool PasteClipboardIfAvailable()
    {
        var data = RichClipboardPaste.TryGetClipboardDataObject();
        if (data is null)
            return false;

        var plainText = RichClipboardPaste.TryGetPlainText(data);
        if (string.IsNullOrWhiteSpace(plainText))
            return false;

        var pasted = TryPasteDataObject(data, forcePlain: false);
        if (pasted)
        {
            _modified = true;
            UpdateStatus();
            if (_isRichTextMode) RichEditorBox.Focus();
            else EditorTextBox.Focus();
        }
        return pasted;
    }

    internal bool TryPasteDataObject(IDataObject data, bool forcePlain = false)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (_isRichTextMode)
        {
            var ok = forcePlain
                ? RichClipboardPaste.PastePlainText(RichEditorBox, data)
                : RichClipboardPaste.PasteRich(RichEditorBox, data, _editorBackgroundColor);
            if (ok)
            {
                _modified = true;
                UpdateStatus();
            }
            return ok;
        }

        var plain = RichClipboardPaste.TryGetPlainText(data);
        if (string.IsNullOrEmpty(plain))
            return false;

        var normalized = PlainTextPaste.NormalizeNewLines(EditorTextBox.Document, EditorTextBox.TextArea.Caret.Line, plain);
        EditorTextBox.TextArea.Selection.ReplaceSelectionWithText(normalized);
        EditorTextBox.TextArea.Caret.BringCaretToView();
        return true;
    }

    private bool TryPromoteToRichPaste(IDataObject data)
    {
        if (_forcePlainPaste || SelectedLanguage != "TXT" || !RichClipboardPaste.HasRichFormat(data))
            return false;

        var existingText = EditorTextBox.Text;
        var selStart = EditorTextBox.SelectionStart;
        var selLength = EditorTextBox.SelectionLength;

        _syncingRich = true;
        try
        {
            var flowDoc = RichClipboardPaste.CreatePlainFlowDocument(existingText);
            RichEditorBox.Document = flowDoc;
            var startPtr = RichClipboardPaste.GetTextPointerAtCharOffset(flowDoc, selStart);
            var endPtr = selLength > 0
                ? RichClipboardPaste.GetTextPointerAtCharOffset(flowDoc, selStart + selLength)
                : startPtr;
            RichEditorBox.Selection.Select(startPtr, endPtr);
        }
        finally
        {
            _syncingRich = false;
        }

        _isRichTextMode = true;
        EditorTextBox.Visibility = Visibility.Collapsed;
        RichEditorBox.Visibility = Visibility.Visible;

        RichClipboardPaste.PasteRich(RichEditorBox, data, _editorBackgroundColor);
        RichEditorBox.Focus();
        _modified = true;
        UpdateStatus();
        return true;
    }

    private void RichEditorBox_OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject == null) return;
        e.CancelCommand();
        var pasted = _forcePlainPaste
            ? RichClipboardPaste.PastePlainText(RichEditorBox, e.DataObject)
            : RichClipboardPaste.PasteRich(RichEditorBox, e.DataObject, _editorBackgroundColor);
        if (pasted)
        {
            _modified = true;
            UpdateStatus();
        }
    }

    private void RichEditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _richDocumentRevision++;
        if (!_loading && !_syncingRich)
        {
            _modified = true;
            UpdateStatus();
        }
    }

    private void PastePlainText()
    {
        _forcePlainPaste = true;
        try
        {
            if (_isRichTextMode)
                RichEditorBox.Paste();
            else
                EditorTextBox.Paste();
        }
        finally
        {
            _forcePlainPaste = false;
        }
    }

    internal void EnterRichTextModeFromRtfBase64(string base64Rtf)
    {
        var doc = RichClipboardPaste.LoadRtfBase64(base64Rtf, _editorBackgroundColor);
        _syncingRich = true;
        try
        {
            RichEditorBox.Document = doc;
        }
        finally
        {
            _syncingRich = false;
        }
        _isRichTextMode = true;
        EditorTextBox.Visibility = Visibility.Collapsed;
        RichEditorBox.Visibility = Visibility.Visible;
        if (SelectedLanguage != "TXT")
            ChooseLanguage("TXT");
        UpdateStatus();
    }

    public void ConvertToPlainText()
    {
        if (!_isRichTextMode) return;
        ExitRichTextMode(syncTextToAvalon: true);
        EditorTextBox.Focus();
    }

    private void ExitRichTextMode(bool syncTextToAvalon = true)
    {
        if (!_isRichTextMode) return;
        var plain = RichClipboardPaste.ExtractPlainText(RichEditorBox.Document);
        _isRichTextMode = false;
        RichEditorBox.Visibility = Visibility.Collapsed;
        EditorTextBox.Visibility = Visibility.Visible;

        if (syncTextToAvalon)
        {
            var wasLoading = _loading;
            _loading = true;
            try
            {
                using (EditorTextBox.Document.RunUpdate())
                    EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, plain);
            }
            finally
            {
                _loading = wasLoading;
            }
            _modified = true;
        }
        UpdateStatus();
    }

    private void ShowError(string action, Exception error) => MessageBox.Show(this, $"Não foi possível {action} o arquivo.\n{error.Message}", "Bloco de Notas", MessageBoxButton.OK, MessageBoxImage.Error);
}
