using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed class KaraokeAnalysisEditorWindow : Window
{
    internal SummarizedChordSegment[] Chords { get; private set; }
    internal VocalPitchReference? Pitch { get; private set; }
    internal bool ChordsChanged { get; private set; }
    internal bool PitchChanged { get; private set; }
    public sealed class ChordRow
    {
        public double Start { get; set; }
        public double End { get; set; }
        public string Chord { get; set; } = "C";
    }
    internal KaraokeAnalysisEditorWindow(IEnumerable<SummarizedChordSegment> chords, VocalPitchReference? pitch, double sourcePosition, string chordTimeBase = "timeline")
    {
        Chords = chords.ToArray(); Pitch = pitch;
        Title = "Corrigir acordes e notas da voz"; Width = 800; Height = 620; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        Style = (Style)Resources["NativeWindowStyle"];
        var layout = new DockPanel { Margin = new Thickness(14) }; Content = layout;
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom); layout.Children.Add(footer);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap }; footer.Children.Add(status);
        var save = new Button { Content = "Aplicar correções", Margin = new Thickness(0, 8, 0, 0) }; footer.Children.Add(save);
        var tabs = new TabControl(); layout.Children.Add(tabs);
        var rows = new ObservableCollection<ChordRow>(Chords.Select(c => new ChordRow { Start = c.StartSeconds, End = c.EndSeconds, Chord = c.Chord }));
        var grid = new DataGrid { ItemsSource = rows, AutoGenerateColumns = false, CanUserAddRows = true, CanUserDeleteRows = true };
        foreach (var (header, path) in new[] { ("Início (s)", "Start"), ("Fim (s)", "End"), ("Acorde", "Chord") })
            grid.Columns.Add(new DataGridTextColumn { Header = header, Binding = new Binding(path) { ValidatesOnExceptions = true, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus }, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        var chordPanel = new DockPanel();
        var help = new TextBlock { Text = "Edite o nome e os tempos " + (chordTimeBase == "timeline" ? "da mixagem" : "do áudio original da voz") + ". Use a última linha para adicionar; Delete remove. N indica silêncio harmônico.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(help, Dock.Top); chordPanel.Children.Add(help); chordPanel.Children.Add(grid);
        tabs.Items.Add(new TabItem { Header = "Acordes", Content = chordPanel });
        var vocalPanel = new DockPanel();
        var correction = new WrapPanel(); DockPanel.SetDock(correction, Dock.Top); vocalPanel.Children.Add(correction);
        TextBox Field(string label, string value)
        {
            correction.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
            var box = new TextBox { Text = value, Width = 76 }; correction.Children.Add(box); return box;
        }
        var start = Field("Início (s)", Math.Max(0, sourcePosition).ToString("0.###", CultureInfo.InvariantCulture));
        var end = Field("Fim (s)", Math.Min(pitch?.DurationSeconds ?? 0, sourcePosition + 0.5).ToString("0.###", CultureInfo.InvariantCulture));
        NumericFieldKeyboard.SetStep(start,0.01);NumericFieldKeyboard.SetStep(end,0.01);
        var note = Field("Nota", "C4"); var correct = new Button { Content = "Corrigir trecho", IsEnabled = pitch is not null }; correction.Children.Add(correct);
        var points = new DataGrid { IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, EnableRowVirtualization = true };
        points.Columns.Add(new DataGridTextColumn { Header = "Tempo (s)", Binding = new Binding("TimeSeconds") });
        points.Columns.Add(new DataGridTextColumn { Header = "Nota", Binding = new Binding("Note") });
        points.Columns.Add(new DataGridTextColumn { Header = "Hz", Binding = new Binding("Hz") });
        void Refresh() => points.ItemsSource = Pitch?.Points.Select(p => new { p.TimeSeconds, Note = VocalPitchAnalyzer.MidiToNoteName(p.Midi), p.Hz }).ToArray();
        Refresh(); points.SelectionChanged += (_, _) =>
        {
            if (points.SelectedItem is not { } item) return;
            var time = (double)item.GetType().GetProperty("TimeSeconds")!.GetValue(item)!;
            start.Text = time.ToString("0.###", CultureInfo.InvariantCulture);
            end.Text = Math.Min(Pitch!.DurationSeconds, time + Pitch.StepSeconds).ToString("0.###", CultureInfo.InvariantCulture);
            note.Text = (string)item.GetType().GetProperty("Note")!.GetValue(item)!;
        };
        vocalPanel.Children.Add(points); tabs.Items.Add(new TabItem { Header = "Notas da voz (tempos do áudio original)", Content = vocalPanel });
        correct.Click += (_, _) =>
        {
            try
            {
                Pitch = KaraokeAnalysisEditing.CorrectNote(Pitch!, double.Parse(start.Text.Replace(',', '.'), CultureInfo.InvariantCulture),
                    double.Parse(end.Text.Replace(',', '.'), CultureInfo.InvariantCulture), note.Text);
                PitchChanged = true; Refresh(); status.Text = "Correção preparada. Aplique para atualizar a sessão.";
            }
            catch (Exception error) when (error is FormatException or OverflowException) { status.Text = error.Message; }
        };
        save.Click += (_, _) =>
        {
            try
            {
                if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
                    throw new FormatException("Corrija os campos destacados antes de aplicar.");
                var edited = KaraokeAnalysisEditing.ValidateChords(rows.Select(r => new SummarizedChordSegment(r.Chord, null, r.Start, r.End)));
                ChordsChanged = !edited.Select(c => (c.Chord, c.StartSeconds, c.EndSeconds)).SequenceEqual(Chords.Select(c => (c.Chord, c.StartSeconds, c.EndSeconds)));
                Chords = edited; DialogResult = true;
            }
            catch (FormatException error) { status.Text = error.Message; }
        };
    }
}
