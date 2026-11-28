using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;

namespace MaestriniDev.Windows;

public partial class ConsoleWindow
{
    private void FindPrevious(string query)
    {
        if (string.IsNullOrEmpty(query)) return;
        _lastSearch = query;
        var text = EditorTextBox.Text;
        var start = Math.Max(0, EditorTextBox.SelectionStart - 1);
        var index = text.LastIndexOf(query, start, StringComparison.OrdinalIgnoreCase);
        if (index < 0) index = text.LastIndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return;
        EditorTextBox.Select(index, query.Length);
        EditorTextBox.ScrollToLine(EditorTextBox.Document.GetLineByOffset(index).LineNumber);
        EditorTextBox.Focus();
    }

    private void GoToLineDialog()
    {
        var dialog = new Window
        {
            Title = "Ir para linha", Owner = this, Width = 310, Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.ToolWindow, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(18, 30, 45)), Foreground = Brushes.White,
            ShowInTaskbar = false
        };
        var stack = new StackPanel { Margin = new Thickness(15) };
        stack.Children.Add(new TextBlock { Text = $"Número da linha (1–{EditorTextBox.Document.LineCount})" });
        var input = new TextBox { Text = EditorTextBox.Document.GetLineByOffset(EditorTextBox.CaretOffset).LineNumber.ToString(), Margin = new Thickness(0, 8, 0, 8) };
        stack.Children.Add(input);
        var go = new Button { Content = "Ir para linha", Padding = new Thickness(8, 5, 8, 5) };
        go.Click += (_, _) =>
        {
            if (!int.TryParse(input.Text, out var number) || number < 1 || number > EditorTextBox.Document.LineCount)
            {
                MessageBox.Show(dialog, "Número de linha inválido.");
                return;
            }
            EditorTextBox.CaretOffset = EditorTextBox.Document.GetLineByNumber(number).Offset;
            EditorTextBox.ScrollToLine(number);
            dialog.Close();
            EditorTextBox.Focus();
        };
        stack.Children.Add(go);
        dialog.Content = stack;
        dialog.Show();
        input.SelectAll();
        input.Focus();
    }

    private void DuplicateCurrentLine()
    {
        if (EditorTextBox.SelectionLength > 0)
        {
            var text = EditorTextBox.SelectedText;
            EditorTextBox.Document.Insert(EditorTextBox.SelectionStart + EditorTextBox.SelectionLength, text);
            return;
        }
        var line = EditorTextBox.Document.GetLineByOffset(EditorTextBox.CaretOffset);
        var contents = EditorTextBox.Document.GetText(line);
        var newline = EditorTextBox.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        EditorTextBox.Document.Insert(line.EndOffset, newline + contents);
    }

    private void DeleteCurrentLine()
    {
        var line = EditorTextBox.Document.GetLineByOffset(EditorTextBox.CaretOffset);
        var length = line.TotalLength;
        if (length == 0 && line.Offset > 0)
        {
            var before = EditorTextBox.Document.GetLineByNumber(line.LineNumber - 1);
            EditorTextBox.Document.Remove(before.EndOffset, before.DelimiterLength);
        }
        else
        {
            EditorTextBox.Document.Remove(line.Offset, length);
        }
    }

    private void TrimTrailingSpaces()
    {
        var doc = EditorTextBox.Document;
        using (doc.RunUpdate())
        {
            foreach (var line in doc.Lines.Reverse().ToArray())
            {
                var text = doc.GetText(line);
                var trimmed = text.TrimEnd(' ', '\t');
                if (trimmed.Length != text.Length)
                    doc.Remove(line.Offset + trimmed.Length, text.Length - trimmed.Length);
            }
        }
    }

    private void TransformSelectedText(bool upper)
    {
        if (EditorTextBox.SelectionLength == 0) return;
        var selection = EditorTextBox.SelectedText;
        EditorTextBox.SelectedText = upper ? selection.ToUpperInvariant() : selection.ToLowerInvariant();
    }

    private void ShowWordCount()
    {
        var text = EditorTextBox.SelectionLength > 0 ? EditorTextBox.SelectedText : EditorTextBox.Text;
        var count = Regex.Matches(text, @"\S+").Count;
        MessageBox.Show(this, $"{count:N0} palavras\n{text.Length:N0} caracteres\n" +
            (EditorTextBox.SelectionLength > 0 ? "Somente a seleção" : "Documento inteiro"),
            "Estatísticas de texto", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
