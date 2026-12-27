using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed class KaraokeDetectionSettingsWindow : Window
{
    internal KaraokeDetectionSettings Result { get; private set; }
    internal KaraokeDetectionSettingsWindow(KaraokeDetectionSettings settings)
    {
        Result = settings; Title = "Precisão da análise musical"; Width = 540; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        Style = (Style)Resources["NativeWindowStyle"];
        var panel = new StackPanel { Margin = new Thickness(18) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void Label(string text) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) });
        ComboBox Choice(string label, string[] values, string selected)
        { Label(label); var box = new ComboBox { ItemsSource = values, SelectedItem = selected }; panel.Children.Add(box); return box; }
        TextBox Number(string label, double value)
        { Label(label); var box = new TextBox { Text = value.ToString("G", CultureInfo.InvariantCulture) }; NumericFieldKeyboard.SetStep(box,label.Contains("Hz")||label.Contains("ms,")?1:0.01); panel.Children.Add(box); return box; }
        Label("Ajusta a detecção no áudio. A tolerância da avaliação do canto continua separada. Os motores selecionados precisam estar instalados no WSL.");
        var chords = Choice("Motor de acordes", ["chordino", "btc"], settings.ChordEngine);
        var duration = Number("Duração mínima do acorde (s, 0.05–3)", settings.MinimumChordSeconds);
        var merge = new CheckBox { Content = "Unir acordes iguais consecutivos", IsChecked = settings.MergeChords, Margin = new Thickness(0, 8, 0, 0) }; panel.Children.Add(merge);
        var voice = Choice("Motor das notas da voz", ["swiftf0", "pesto"], settings.VocalEngine);
        var confidence = Number("Confiança mínima (0.01–0.99; maior descarta mais detecções)", settings.VocalConfidence);
        var resolution = Number("Resolução das notas (ms, 10–100; menor preserva mudanças rápidas)", settings.VocalStepSeconds * 1000);
        var min = Number("Frequência vocal mínima (Hz, 20–500)", settings.VocalMinHz);
        var max = Number("Frequência vocal máxima (Hz, acima da mínima, até 5000)", settings.VocalMaxHz);
        var instrument = Choice("Leitura das notas instrumentais (requer motor/checkpoint instalado)", ["basic_pitch", "piano_transcription"], settings.InstrumentNoteEngine);
        var noteConfig = settings.NoteParameters ?? new BasicPitchParameters();
        var onset = Number("Basic Pitch: limiar de início (0.05–0.95)", noteConfig.OnsetThreshold);
        var frame = Number("Basic Pitch: limiar de sustentação (0.05–0.95)", noteConfig.FrameThreshold);
        var minimum = Number("Basic Pitch: duração mínima da nota (ms, 10–500)", noteConfig.MinimumNoteLengthMs);
        var low = Number("Basic Pitch: frequência mínima (Hz, 20–1000)", noteConfig.MinimumFrequencyHz);
        var high = Number("Basic Pitch: frequência máxima (Hz, até 5000)", noteConfig.MaximumFrequencyHz);
        var rhythmSource = Choice("Ritmo: áudio direto ou componente percussiva (HPSS)", ["direct", "hpss"], settings.RhythmSource);
        var dbn = new CheckBox { Content = "Ritmo: pós-processamento DBN (requer dependências locais)", IsChecked = settings.RhythmDbn }; panel.Children.Add(dbn);
        Label("Aumentar filtros reduz oscilações, mas pode ocultar notas curtas ou suaves. Uma resolução menor não cria informação ausente no áudio.");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap }; panel.Children.Add(status);
        var apply = new Button { Content = "Aplicar configurações", Margin = new Thickness(0, 12, 0, 0), IsDefault = true }; panel.Children.Add(apply);
        static double Read(TextBox box) => double.Parse(box.Text.Replace(',', '.'), CultureInfo.InvariantCulture);
        apply.Click += (_, _) =>
        {
            try
            {
                Result = new KaraokeDetectionSettings((string)chords.SelectedItem, Read(duration), merge.IsChecked == true,
                    (string)voice.SelectedItem, Read(confidence), Read(resolution) / 1000, Read(min), Read(max), (string)instrument.SelectedItem,
                    noteConfig with { OnsetThreshold = Read(onset), FrameThreshold = Read(frame), MinimumNoteLengthMs = Read(minimum), MinimumFrequencyHz = Read(low), MaximumFrequencyHz = Read(high) },
                    (string)rhythmSource.SelectedItem, dbn.IsChecked == true).Validate();
                DialogResult = true;
            }
            catch (Exception error) when (error is FormatException or OverflowException) { status.Text = error.Message; }
        };
    }
}
