using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private static readonly List<string> EditorClipboardHistory = new();
    private const int ClipboardHistoryLimit = 5;

    private void EditorTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            PastePlainText();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key == Key.C)
        {
            if (!string.IsNullOrEmpty(EditorTextBox.SelectedText))
            {
                CopyWithHistory(false);
                e.Handled = true;
            }
        }
        else if (e.Key == Key.X)
        {
            if (!string.IsNullOrEmpty(EditorTextBox.SelectedText))
            {
                CopyWithHistory(false);
                EditorTextBox.SelectedText = string.Empty;
                e.Handled = true;
            }
        }
    }

    private void RichEditorBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            PastePlainText();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (e.Key is Key.C or Key.X)
            RecordClipboardHistory(RichEditorBox.Selection.Text);
    }

    private void CopyWithHistory(bool entireDocument)
    {
        var text = entireDocument ? EditorTextBox.Text : EditorTextBox.SelectedText;
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); }
        catch (COMException) { }
        RecordClipboardHistory(text);
    }

    private static void RecordClipboardHistory(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        EditorClipboardHistory.RemoveAll(value => string.Equals(value, text, StringComparison.Ordinal));
        EditorClipboardHistory.Insert(0, text);
        if (EditorClipboardHistory.Count > ClipboardHistoryLimit)
            EditorClipboardHistory.RemoveRange(ClipboardHistoryLimit, EditorClipboardHistory.Count - ClipboardHistoryLimit);
    }

    private void OpenClipboardHistory()
    {
        var window = CreateEditorToolWindow("Colar — últimas 5 cópias", 440, 360);
        var panel = new StackPanel { Margin = new Thickness(12) };
        if (EditorClipboardHistory.Count == 0)
            panel.Children.Add(new TextBlock { Text = "Nenhuma cópia feita pelos comandos do editor nesta sessão.", TextWrapping = TextWrapping.Wrap });
        foreach (var entry in EditorClipboardHistory.ToArray())
        {
            var preview = entry.Replace('\r', ' ').Replace('\n', ' ');
            if (preview.Length > 100) preview = preview[..100] + "…";
            var button = new Button { Content = preview, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(9), ToolTip = entry };
            button.Click += (_, _) =>
            {
                if (_isRichTextMode)
                {
                    RichEditorBox.Selection.Text = entry;
                    RichEditorBox.CaretPosition = RichEditorBox.Selection.End;
                    RichEditorBox.Selection.Select(RichEditorBox.CaretPosition, RichEditorBox.CaretPosition);
                    RichEditorBox.Focus();
                    _modified = true;
                    UpdateStatus();
                }
                else
                {
                    var normalized = PlainTextPaste.NormalizeNewLines(EditorTextBox.Document, EditorTextBox.TextArea.Caret.Line, entry);
                    EditorTextBox.TextArea.Selection.ReplaceSelectionWithText(normalized);
                    EditorTextBox.TextArea.Caret.BringCaretToView();
                    EditorTextBox.Focus();
                }
                window.Close();
            };
            panel.Children.Add(button);
        }
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        window.Show();
    }

    private Window CreateEditorToolWindow(string title, double width, double height) => new()
    {
        Title = title, Owner = this, Width = width, Height = height,
        MinWidth = 350, MinHeight = 220, WindowStartupLocation = WindowStartupLocation.CenterOwner,
        WindowStyle = WindowStyle.ToolWindow, Background = new SolidColorBrush(Color.FromRgb(18, 30, 45)),
        Foreground = Brushes.White, ShowInTaskbar = false
    };

    private static TextBox NumberField(string value) => new()
    {
        Text = value, MinWidth = 90, Height = 29, Padding = new Thickness(7, 4, 7, 4),
        Margin = new Thickness(0, 5, 0, 10)
    };

    private static void AddField(Panel panel, string label, UIElement control)
    {
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(control);
    }

    private void OpenFormattingOptions()
    {
        var dialog = CreateEditorToolWindow("Recuo, formatação e linhas vazias", 470, 570);
        var root = new StackPanel { Margin = new Thickness(17) };
        var indent = NumberField(IndentSize.ToString(CultureInfo.InvariantCulture));
        var before = NumberField("0");
        var after = NumberField("0");
        var maxBlank = NumberField("1");
        var scope = new ComboBox { Height = 30, Margin = new Thickness(0, 5, 0, 13) };
        scope.Items.Add("Documento inteiro");
        scope.Items.Add("Somente linhas selecionadas");
        scope.SelectedIndex = EditorTextBox.SelectionLength > 0 ? 1 : 0;
        AddField(root, "Aplicar em", scope);
        AddField(root, "Quantidade de espaços por nível de recuo (1–16)", indent);
        AddField(root, "Inserir linhas vazias antes do trecho (0–50)", before);
        AddField(root, "Inserir linhas vazias depois do trecho (0–50)", after);
        AddField(root, "Máximo de linhas vazias consecutivas (0–50)", maxBlank);
        var convertTabs = new CheckBox { Content = "Converter tabulações em espaços", IsChecked = true, Margin = new Thickness(0, 4, 0, 8) };
        var trim = new CheckBox { Content = "Remover espaços no final das linhas", IsChecked = false, Margin = new Thickness(0, 4, 0, 8) };
        var normalize = new CheckBox { Content = "Limitar linhas vazias consecutivas", IsChecked = true, Margin = new Thickness(0, 4, 0, 8) };
        root.Children.Add(convertTabs);
        root.Children.Add(trim);
        root.Children.Add(normalize);
        var message = new TextBlock { Foreground = Brushes.LightGreen, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
        root.Children.Add(message);
        var apply = new Button { Content = "Aplicar e continuar", Padding = new Thickness(10, 8, 10, 8) };
        apply.Click += (_, _) =>
        {
            if (!int.TryParse(indent.Text, out var size) || size is < 1 or > 16 ||
                !int.TryParse(before.Text, out var beforeCount) || beforeCount is < 0 or > 50 ||
                !int.TryParse(after.Text, out var afterCount) || afterCount is < 0 or > 50 ||
                !int.TryParse(maxBlank.Text, out var maximum) || maximum is < 0 or > 50)
            {
                message.Text = "Preencha os valores numéricos dentro dos limites indicados.";
                return;
            }
            ChooseIndent(size);
            var selected = scope.SelectedIndex == 1 && EditorTextBox.SelectionLength > 0;
            var start = selected ? EditorTextBox.SelectionStart : 0;
            var length = selected ? EditorTextBox.SelectionLength : EditorTextBox.Document.TextLength;
            if (selected)
            {
                var first = EditorTextBox.Document.GetLineByOffset(start);
                var last = EditorTextBox.Document.GetLineByOffset(start + length - 1);
                start = first.Offset;
                length = last.EndOffset - start;
            }
            var input = EditorTextBox.Document.GetText(start, length);
            var lineBreak = input.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var output = input.Replace("\r\n", "\n").Replace('\r', '\n');
            if (convertTabs.IsChecked == true) output = output.Replace("\t", new string(' ', size));
            if (trim.IsChecked == true) output = Regex.Replace(output, @"[ \t]+(?=\n|$)", "");
            if (normalize.IsChecked == true) output = Regex.Replace(output, @"\n{" + (maximum + 2) + @",}", new string('\n', maximum + 1));
            output = new string('\n', beforeCount) + output + new string('\n', afterCount);
            if (lineBreak == "\r\n") output = output.Replace("\n", "\r\n");
            using (EditorTextBox.Document.RunUpdate()) EditorTextBox.Document.Replace(start, length, output);
            message.Text = $"Aplicado: recuo {size}, {beforeCount} linha(s) antes, {afterCount} depois.";
        };
        root.Children.Add(apply);
        dialog.Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dialog.Show();
    }

    private void RemoveEmptyLines()
    {
        var text = EditorTextBox.Text;
        var output = Regex.Replace(text, @"(?m)^[ \t]*\r?\n", "");
        if (output != text) EditorTextBox.Document.Replace(0, EditorTextBox.Document.TextLength, output);
    }

    private void TransformCase(string mode)
    {
        var selected = EditorTextBox.SelectedText;
        if (selected.Length == 0) return;
        var words = Regex.Matches(selected, @"\p{Lu}+(?=\p{Lu}\p{Ll}|[^\p{L}\p{M}]|$)|\p{Lu}?[\p{Ll}\p{M}]+|[\p{L}\p{M}]+|\p{Nd}+")
            .Select(m => m.Value.ToLowerInvariant()).ToArray();
        if (words.Length == 0) return;
        static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];
        var transformed = mode switch
        {
            "camel" => words[0] + string.Concat(words.Skip(1).Select(Capitalize)),
            "pascal" => string.Concat(words.Select(Capitalize)),
            "snake" => string.Join("_", words),
            "kebab" => string.Join("-", words),
            "constant" => string.Join("_", words).ToUpperInvariant(),
            "title" => string.Join(" ", words.Select(Capitalize)),
            _ => selected
        };
        EditorTextBox.SelectedText = transformed;
    }
    internal void OpenGlobalFontPanel()
    {
        var dialog = CreateEditorToolWindow("Tipografia visual do editor", 470, 410);
        var root = new StackPanel { Margin = new Thickness(17) };
        var fontFamily = new ComboBox { IsEditable = true, Height = 30, Margin = new Thickness(0, 5, 0, 11) };
        foreach (var installed in Fonts.SystemFontFamilies.OrderBy(font => font.Source))
            fontFamily.Items.Add(installed.Source);
        fontFamily.Text = EditorTextBox.FontFamily.Source;
        var fontSize = NumberField(EditorTextBox.FontSize.ToString(CultureInfo.InvariantCulture));
        var fontWeight = new ComboBox { Height = 30, Margin = new Thickness(0, 5, 0, 11) };
        foreach (var value in new[] { "Thin", "ExtraLight", "Light", "Normal", "Medium", "SemiBold", "Bold", "ExtraBold", "Black" })
            fontWeight.Items.Add(value);
        fontWeight.SelectedItem = EditorTextBox.FontWeight.ToString();
        AddField(root, "Família de fonte", fontFamily);
        AddField(root, "Tamanho (6–128)", fontSize);
        AddField(root, "Peso da fonte", fontWeight);
        var sample = new TextBlock { Text = "Aa Bb 0123 — Prévia da tipografia", Margin = new Thickness(0, 5, 0, 15) };
        root.Children.Add(sample);
        var message = new TextBlock { Foreground = Brushes.LightGreen, TextWrapping = TextWrapping.Wrap };
        root.Children.Add(message);
        void Preview()
        {
            if (double.TryParse(fontSize.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 6 and <= 128)
                sample.FontSize = Math.Min(parsed, 48);
            if (!string.IsNullOrWhiteSpace(fontFamily.Text))
                sample.FontFamily = new FontFamily(fontFamily.Text);
            sample.FontWeight = ParseWeight(fontWeight.SelectedItem?.ToString());
        }
        fontSize.TextChanged += (_, _) => Preview();
        fontFamily.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => Preview()));
        fontWeight.SelectionChanged += (_, _) => Preview();
        Preview();
        var apply = new Button { Content = "Aplicar e continuar", Padding = new Thickness(9), Margin = new Thickness(0, 10, 0, 0) };
        apply.Click += (_, _) =>
        {
            if (!double.TryParse(fontSize.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) || parsed is < 6 or > 128)
            {
                message.Text = "Escolha tamanho entre 6 e 128.";
                return;
            }
            var installed = Fonts.SystemFontFamilies.FirstOrDefault(font => font.Source.Equals(fontFamily.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            if (installed == null) { message.Text = "Escolha uma família instalada no Windows."; return; }
            ChooseFont(installed.Source);
            ChooseFontSize(parsed);
            ChooseFontWeight(ParseWeight(fontWeight.SelectedItem?.ToString()));
            message.Text = "Fonte aplicada ao editor. Estilos específicos por categoria prevalecem sobre a fonte global.";
        };
        root.Children.Add(apply);
        dialog.Content = root;
        dialog.Show();
    }

}
