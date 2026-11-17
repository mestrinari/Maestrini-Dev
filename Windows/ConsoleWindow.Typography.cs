using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private sealed class TypographySettings
    {
        public string? Family { get; set; }
        public double? Size { get; set; }
        public FontWeight? Weight { get; set; }
        public Color? Color { get; set; }

        public TypographySettings Copy() => new() { Family = Family, Size = Size, Weight = Weight, Color = Color };
    }

    private sealed record SelectionStyle(int Start, int End, TypographySettings Settings);

    private readonly Dictionary<string, TypographySettings> _tokenStyles = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SelectionStyle> _selectionStyles = new();
    private TokenTypographyTransformer? _typographyTransformer;
    private Window? _typographyDialog;
    private static readonly string TypographyPreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MaestriniDev", "EditorTypography.json");
    private sealed class SavedTypography
    {
        public string? Family { get; set; }
        public double? Size { get; set; }
        public string? Weight { get; set; }
        public string? Color { get; set; }
    }
    private static FontWeight ParseWeight(string? name) => name switch
    {
        "Thin" => FontWeights.Thin, "ExtraLight" => FontWeights.ExtraLight,
        "Light" => FontWeights.Light, "Medium" => FontWeights.Medium,
        "SemiBold" => FontWeights.SemiBold, "Bold" => FontWeights.Bold,
        "ExtraBold" => FontWeights.ExtraBold, "Black" => FontWeights.Black,
        _ => FontWeights.Normal
    };
    private void LoadTypographyPreferences()
    {
        try
        {
            if (!File.Exists(TypographyPreferencesPath)) return;
            var saved = JsonSerializer.Deserialize<Dictionary<string, SavedTypography>>(
                File.ReadAllText(TypographyPreferencesPath));
            if (saved == null) return;
            foreach (var (kind, value) in saved)
            {
                if (!TypographyTypes.Contains(kind)) continue;
                Color? color = null;
                if (!string.IsNullOrWhiteSpace(value.Color))
                    color = (Color)ColorConverter.ConvertFromString(value.Color);
                _tokenStyles[kind] = new TypographySettings
                {
                    Family = value.Family,
                    Size = value.Size is >= 6 and <= 128 ? value.Size : null,
                    Weight = value.Weight == null ? null : ParseWeight(value.Weight),
                    Color = color
                };
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"Erro ao carregar fontes: {exception}");
        }
    }
    private bool SaveTypographyPreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TypographyPreferencesPath)!);
            var saved = _tokenStyles.ToDictionary(entry => entry.Key, entry => new SavedTypography
            {
                Family = entry.Value.Family,
                Size = entry.Value.Size,
                Weight = entry.Value.Weight?.ToString(),
                Color = entry.Value.Color?.ToString()
            });
            var temporary = TypographyPreferencesPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, TypographyPreferencesPath, true);
            return true;
        }
        catch (Exception exception)
        {
            MessageBox.Show(this, $"Não foi possível persistir as fontes por tipo: {exception.Message}");
            return false;
        }
    }

    private static readonly string[] TypographyTypes =
    [
        "Texto comum", "Palavras-chave", "Tipos e classes", "Strings", "Números",
        "Comentários", "Operadores", "Propriedades e métodos", "Tags JSX",
        "Atributos JSX", "Cabeçalhos Markdown", "Links Markdown", "Código Markdown"
    ];

    internal void InitializeAdvancedTypography()
    {
        LoadTypographyPreferences();
        _typographyTransformer = new TokenTypographyTransformer(this);
        EditorTextBox.TextArea.TextView.LineTransformers.Add(_typographyTransformer);
        EditorTextBox.Document.Changed += (_, _) =>
        {
            if (_selectionStyles.Count > 0)
            {
                _selectionStyles.Clear();
                RefreshTypography();
            }
        };
    }

    internal void ClearSelectionStyle()
    {
        _selectionStyles.Clear();
        RefreshTypography();
    }

    internal void ResetTypeStyles()
    {
        _tokenStyles.Clear();
        _selectionStyles.Clear();
        SaveTypographyPreferences();
        RefreshTypography();
    }

    private void RefreshTypography()
    {
        EditorTextBox.TextArea.TextView.Redraw();
        EditorTextBox.TextArea.TextView.InvalidateMeasure();
        EditorTextBox.TextArea.TextView.InvalidateVisual();
    }

    internal void OpenTypographyDialog(string section)
    {
        if (_typographyDialog is { IsLoaded: true })
        {
            _typographyDialog.Activate();
            return;
        }
        var dialog = new Window
        {
            Title = "Fonte e estilos por tipo — Maestrini Dev", Owner = this,
            Width = 485, Height = 550, MinWidth = 405, MinHeight = 465,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.ToolWindow,
            Background = new SolidColorBrush(Color.FromRgb(18, 30, 45)), Foreground = Brushes.White,
            ShowInTaskbar = false, ResizeMode = ResizeMode.CanResize
        };
        _typographyDialog = dialog;
        dialog.Closed += (_, _) => _typographyDialog = null;
        var root = new DockPanel { Margin = new Thickness(16) };
        dialog.Content = root;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        var controls = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = controls, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        controls.Children.Add(new TextBlock { Text = "Aplicar alterações a", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
        var scope = new ComboBox { Height = 31, Margin = new Thickness(0, 0, 0, 12) };
        scope.Items.Add("Todo o editor");
        scope.Items.Add("Somente a seleção");
        foreach (var kind in TypographyTypes) scope.Items.Add($"Tipo: {kind}");
        controls.Children.Add(scope);
        controls.Children.Add(new TextBlock { Text = "Família da fonte" });
        var family = new ComboBox { Height = 31, IsEditable = true, Margin = new Thickness(0, 4, 0, 12) };
        foreach (var font in Fonts.SystemFontFamilies.OrderBy(font => font.Source)) family.Items.Add(font.Source);
        controls.Children.Add(family);
        controls.Children.Add(new TextBlock { Text = "Tamanho em px (6 a 128)" });
        var size = new ComboBox { Height = 31, IsEditable = true, Margin = new Thickness(0, 4, 0, 12) };
        foreach (var number in new[] { 9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24, 28, 32, 36, 40, 48, 56, 64, 72, 96, 128 })
            size.Items.Add(number.ToString(CultureInfo.InvariantCulture));
        controls.Children.Add(size);
        controls.Children.Add(new TextBlock { Text = "Peso da fonte" });
        var weight = new ComboBox { Height = 31, Margin = new Thickness(0, 4, 0, 12) };
        foreach (var option in new[] { "Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black" })
            weight.Items.Add(option);
        controls.Children.Add(weight);
        controls.Children.Add(new TextBlock { Text = "Cor hexadecimal (#RRGGBB)" });
        var color = new ComboBox { Height = 31, IsEditable = true, Margin = new Thickness(0, 4, 0, 12) };
        foreach (var option in new[] { "#F2F6FF", "#FFFFFF", "#8DE6A6", "#56CCF2", "#FFCA7A", "#D8A2FF", "#FF7F90", "#AAB7C8", "#000000" })
            color.Items.Add(option);
        controls.Children.Add(color);
        var hint = new TextBlock
        {
            Text = "Cada tipo mantém suas próprias configurações. Aplicar não fecha esta janela. Alterar a categoria carrega os valores já atribuídos a ela.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 5, 0, 10)
        };
        controls.Children.Add(hint);
        var feedback = new TextBlock { Foreground = Brushes.LightGreen, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
        controls.Children.Add(feedback);
        var close = new Button { Content = "Fechar", Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4) };
        close.Click += (_, _) => dialog.Close();
        var apply = new Button { Content = "Aplicar e continuar", Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(4) };
        actions.Children.Add(close);
        actions.Children.Add(apply);
        void LoadScope()
        {
            TypographySettings values;
            if (scope.SelectedIndex >= 2 && _tokenStyles.TryGetValue(TypographyTypes[scope.SelectedIndex - 2], out var saved))
                values = saved;
            else if (scope.SelectedIndex == 1 && _selectionStyles.Count > 0)
                values = _selectionStyles[^1].Settings;
            else if (scope.SelectedIndex >= 2)
                values = new TypographySettings();
            else
                values = new TypographySettings
                {
                    Family = EditorTextBox.FontFamily.Source,
                    Size = EditorTextBox.FontSize,
                    Weight = EditorTextBox.FontWeight,
                    Color = (EditorTextBox.Foreground as SolidColorBrush)?.Color
                };
            family.Text = values.Family ?? EditorTextBox.FontFamily.Source;
            size.Text = (values.Size ?? EditorTextBox.FontSize).ToString(CultureInfo.InvariantCulture);
            weight.SelectedItem = values.Weight?.ToString() ?? EditorTextBox.FontWeight.ToString();
            color.Text = values.Color?.ToString() ?? (EditorTextBox.Foreground as SolidColorBrush)?.Color.ToString() ?? "#F2F6FF";
            feedback.Text = scope.SelectedIndex >= 2 ? $"Editando {TypographyTypes[scope.SelectedIndex - 2]}" : "";
        }
        scope.SelectionChanged += (_, _) => LoadScope();
        scope.SelectedIndex = EditorTextBox.SelectionLength > 0 ? 1 : 0;
        apply.Click += (_, _) =>
        {
            if (!double.TryParse(size.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var px) || px is < 6 or > 128)
            {
                MessageBox.Show(dialog, "Informe tamanho entre 6 e 128 px, usando ponto decimal.");
                return;
            }
            Color parsedColor;
            try { parsedColor = (Color)ColorConverter.ConvertFromString(color.Text); }
            catch { MessageBox.Show(dialog, "Cor inválida. Utilize #RRGGBB."); return; }
            FontFamily parsedFamily;
            try { parsedFamily = new FontFamily(family.Text); }
            catch { MessageBox.Show(dialog, "Família inválida."); return; }
            var settings = new TypographySettings();
            if (section is "all" or "family") settings.Family = parsedFamily.Source;
            if (section is "all" or "size") settings.Size = px;
            if (section is "all" or "weight") settings.Weight = ParseWeight(weight.SelectedItem?.ToString());
            if (section is "all" or "color") settings.Color = parsedColor;
            if (scope.SelectedIndex == 0)
            {
                if (settings.Family != null) ChooseFont(settings.Family);
                if (settings.Size.HasValue) ChooseFontSize(settings.Size.Value);
                if (settings.Weight.HasValue) ChooseFontWeight(settings.Weight.Value);
                if (settings.Color.HasValue) ChooseFontColor(settings.Color.Value);
            }
            else if (scope.SelectedIndex == 1)
            {
                if (EditorTextBox.SelectionLength == 0)
                {
                    MessageBox.Show(dialog, "Selecione um trecho antes de aplicar.");
                    return;
                }
                _selectionStyles.Add(new SelectionStyle(EditorTextBox.SelectionStart,
                    EditorTextBox.SelectionStart + EditorTextBox.SelectionLength, settings));
            }
            else
            {
                var kind = TypographyTypes[scope.SelectedIndex - 2];
                if (!_tokenStyles.TryGetValue(kind, out var existing)) existing = new TypographySettings();
                if (settings.Family != null) existing.Family = settings.Family;
                if (settings.Size.HasValue) existing.Size = settings.Size;
                if (settings.Weight.HasValue) existing.Weight = settings.Weight;
                if (settings.Color.HasValue) existing.Color = settings.Color;
                _tokenStyles[kind] = existing;
                if (!SaveTypographyPreferences()) return;
            }
            RefreshTypography();
            feedback.Text = scope.SelectedIndex >= 2
                ? $"Aplicado e salvo: {TypographyTypes[scope.SelectedIndex - 2]}. Selecione outro tipo para continuar."
                : "Estilo aplicado. Você pode continuar editando.";
        };
        dialog.Show();
    }

    private sealed class TokenTypographyTransformer(ConsoleWindow editor) : DocumentColorizingTransformer
    {
        private static readonly Regex CodeTokens = new(
            @"(?<Comentários>//[^\r\n]*|/\*.*?\*/)|(?<Strings>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`)|(?<Números>\b\d+(?:\.\d+)?\b)|(?<PalavrasChave>\b(?:public|private|protected|internal|class|interface|struct|record|return|new|using|namespace|const|static|async|await|void|if|else|switch|case|default|for|foreach|while|break|continue|var|let|function|import|export|from|extends|implements|readonly|true|false|null|undefined|try|catch|finally|throw|this|typeof)\b)|(?<Tipos>\b[A-Z][A-Za-z_0-9]*\b)|(?<Operadores>[=+*/%!?&|<>-]+)", RegexOptions.Compiled);
        private static readonly Regex MarkdownTokens = new(
            @"(?<Cabeçalhos>^\s*#{1,6}\s+[^\r\n]+)|(?<Links>\[[^\]]+\]\([^)]*\))|(?<Codigo>`[^`]+`)", RegexOptions.Compiled);
        private static readonly Regex MemberTokens = new(@"\b[a-zA-Z_][\w]*(?=\s*\()|(?<=\.)[a-zA-Z_][\w]*", RegexOptions.Compiled);
        private static readonly Regex JsxTokens = new(@"(?<Tags></?[A-Za-z][\w.:-]*)|(?<Atributos>\b[a-zA-Z][\w-]*(?=\s*=))", RegexOptions.Compiled);

        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0) return;
            var text = CurrentContext.Document.GetText(line);
            var language = editor.SelectedLanguage;
            var isMarkdown = language is "Markdown" or ".md";
            var isCode = language is "CS" or "C#" or ".cs" or "JS" or "JSX" or "TSX" or "JSON" or "CSS";
            if (editor._tokenStyles.TryGetValue("Texto comum", out var plain))
                ApplyRange(line.Offset, line.EndOffset, plain);
            if (isCode)
            {
                foreach (Match match in CodeTokens.Matches(text))
                {
                    var category = match.Groups["Comentários"].Success ? "Comentários" :
                        match.Groups["Strings"].Success ? "Strings" :
                        match.Groups["Números"].Success ? "Números" :
                        match.Groups["PalavrasChave"].Success ? "Palavras-chave" :
                        match.Groups["Tipos"].Success ? "Tipos e classes" : "Operadores";
                    if (editor._tokenStyles.TryGetValue(category, out var custom))
                        ApplyRange(line.Offset + match.Index, line.Offset + match.Index + match.Length, custom);
                }
                if (editor._tokenStyles.TryGetValue("Propriedades e métodos", out var members))
                    foreach (Match match in MemberTokens.Matches(text))
                        ApplyRange(line.Offset + match.Index, line.Offset + match.Index + match.Length, members);
                if (language is "JSX" or "TSX")
                {
                    foreach (Match match in JsxTokens.Matches(text))
                    {
                        var category = match.Groups["Tags"].Success ? "Tags JSX" : "Atributos JSX";
                        if (editor._tokenStyles.TryGetValue(category, out var custom))
                            ApplyRange(line.Offset + match.Index, line.Offset + match.Index + match.Length, custom);
                    }
                }
            }
            else if (isMarkdown)
            {
                foreach (Match match in MarkdownTokens.Matches(text))
                {
                    var category = match.Groups["Cabeçalhos"].Success ? "Cabeçalhos Markdown" :
                        match.Groups["Links"].Success ? "Links Markdown" : "Código Markdown";
                    if (editor._tokenStyles.TryGetValue(category, out var custom))
                        ApplyRange(line.Offset + match.Index, line.Offset + match.Index + match.Length, custom);
                }
            }
            foreach (var span in editor._selectionStyles)
            {
                var start = Math.Max(line.Offset, span.Start);
                var end = Math.Min(line.EndOffset, span.End);
                if (start < end) ApplyRange(start, end, span.Settings);
            }
        }

        private void ApplyRange(int start, int end, TypographySettings settings)
        {
            if (start >= end) return;
            ChangeLinePart(start, end, element =>
            {
                if (settings.Color.HasValue) element.TextRunProperties.SetForegroundBrush(new SolidColorBrush(settings.Color.Value));
                if (settings.Size.HasValue) element.TextRunProperties.SetFontRenderingEmSize(settings.Size.Value);
                if (settings.Family != null || settings.Weight.HasValue)
                {
                    var typeface = element.TextRunProperties.Typeface;
                    element.TextRunProperties.SetTypeface(new Typeface(
                        settings.Family == null ? typeface.FontFamily : new FontFamily(settings.Family),
                        typeface.Style, settings.Weight ?? typeface.Weight, typeface.Stretch));
                }
            });
        }
    }
}
