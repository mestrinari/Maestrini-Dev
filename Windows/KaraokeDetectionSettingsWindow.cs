using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed class KaraokeDetectionSettingsWindow : Window
{
    internal KaraokeDetectionSettings Result { get; private set; }
    internal KaraokeDetectionSettingsWindow(KaraokeDetectionSettings settings,
        Func<CancellationToken, Task<(bool Available, string Message)>>? pianoProbe = null)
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
        var presets = Choice("Preset de voz e acordes", ["Personalizado", .. KaraokeDetectionSettings.Presets.Select(p => p.Name)], "Personalizado");
        presets.Name = "AnalysisPresetBox";
        var chords = Choice("Motor de acordes", ["chordino", "btc"], settings.ChordEngine);
        var duration = Number("Duração mínima do acorde (s, 0.05–3)", settings.MinimumChordSeconds);
        var merge = new CheckBox { Content = "Unir acordes iguais consecutivos", IsChecked = settings.MergeChords, Margin = new Thickness(0, 8, 0, 0) }; panel.Children.Add(merge);
        var vocabulary = Choice("Vocabulário de acordes do BTC", ["auto", "25", "170"], settings.BtcVocabulary);
        var chordOffset = Number("Deslocamento dos acordes da mixagem (ms, −500 a +500; positivo atrasa)", settings.ChordOffsetMs);
        var voice = Choice("Motor das notas da voz", ["swiftf0", "pesto"], settings.VocalEngine);
        var confidence = Number("Confiança mínima (0.01–0.99; maior descarta mais detecções)", settings.VocalConfidence);
        var resolution = Number("Resolução das notas (ms, 10–100; menor preserva mudanças rápidas)", settings.VocalStepSeconds * 1000);
        var min = Number("Frequência vocal mínima (Hz, 20–500)", settings.VocalMinHz);
        var max = Number("Frequência vocal máxima (Hz, acima da mínima, até 5000)", settings.VocalMaxHz);
        var octave = new CheckBox { Content = "Corrigir saltos e sequências duvidosas de oitava na voz", IsChecked = settings.CorrectVocalOctaveJumps, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(octave);
        var secondary = new CheckBox { Content = "Usar o segundo motor para preencher lacunas de detecção (mais lento)", IsChecked = settings.UseSecondaryVocalEngine };
        panel.Children.Add(secondary);
        var vocalMono = new CheckBox { Name = "VocalMonophonicCheck", Content = "Voz: separar notas sem sobrepor (melodia única, sem arranjos de voz)", IsChecked = settings.VocalMonophonicNoOverlap || settings.FitVocalNotesToLyrics, Margin = new Thickness(0, 6, 0, 0) };
        panel.Children.Add(vocalMono);
        var vocalFitLyrics = new CheckBox { Name = "VocalFitLyricsCheck", Content = "Voz: encaixar sempre nota da voz com a letra (sílabas/palavras)", IsChecked = settings.FitVocalNotesToLyrics, Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(vocalFitLyrics);
        vocalFitLyrics.Checked += (_, _) => vocalMono.IsChecked = true;
        var snap = Number("Janela para encaixar voz e letra (ms, 0–500)", settings.VocalLyricSnapSeconds * 1000);
        presets.SelectionChanged += (_, _) =>
        {
            if (presets.SelectedIndex <= 0) return;
            var preset = KaraokeDetectionSettings.Presets[presets.SelectedIndex - 1].Settings;
            static void Set(TextBox box, double value) => box.Text = value.ToString("G", CultureInfo.InvariantCulture);
            chords.SelectedItem = preset.ChordEngine;
            Set(duration, preset.MinimumChordSeconds);
            merge.IsChecked = preset.MergeChords;
            vocabulary.SelectedItem = preset.BtcVocabulary;
            voice.SelectedItem = preset.VocalEngine;
            Set(confidence, preset.VocalConfidence);
            Set(resolution, preset.VocalStepSeconds * 1000);
            Set(min, preset.VocalMinHz);
            Set(max, preset.VocalMaxHz);
            octave.IsChecked = preset.CorrectVocalOctaveJumps;
            secondary.IsChecked = preset.UseSecondaryVocalEngine;
            vocalMono.IsChecked = preset.VocalMonophonicNoOverlap;
            vocalFitLyrics.IsChecked = preset.FitVocalNotesToLyrics;
            Set(snap, preset.VocalLyricSnapSeconds * 1000);
        };
        var instrument = Choice("Leitura das notas instrumentais (requer motor/checkpoint instalado)", ["basic_pitch", "piano_transcription"], settings.InstrumentNoteEngine);
        var pianoStatus = new TextBlock { Name = "PianoPreflightStatus", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
        panel.Children.Add(pianoStatus);
        var noteConfig = settings.NoteParameters ?? new BasicPitchParameters();
        var onset = Number("Basic Pitch: limiar de início (0.05–0.95)", noteConfig.OnsetThreshold);
        var frame = Number("Basic Pitch: limiar de sustentação (0.05–0.95)", noteConfig.FrameThreshold);
        var minimum = Number("Basic Pitch: duração mínima da nota (ms, 10–500)", noteConfig.MinimumNoteLengthMs);
        var low = Number("Basic Pitch: frequência mínima (Hz, 20–1000)", noteConfig.MinimumFrequencyHz);
        var high = Number("Basic Pitch: frequência máxima (Hz, até 5000)", noteConfig.MaximumFrequencyHz);
        var rhythmSource = Choice("Ritmo: áudio direto ou componente percussiva (HPSS)", ["direct", "hpss"], settings.RhythmSource);
        var dbn = new CheckBox { Content = "Ritmo: pós-processamento DBN (requer dependências locais)", IsChecked = settings.RhythmDbn }; panel.Children.Add(dbn);
        var mixPolicy = Choice("Política da mixagem (acordes, partes e Maestro: audible = mix audível; all_enabled = trilhas habilitadas sem mute/solo)", ["audible", "all_enabled"], settings.MixPolicy);
        Label("Aumentar filtros reduz oscilações, mas pode ocultar notas curtas ou suaves. Uma resolução menor não cria informação ausente no áudio.");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap }; panel.Children.Add(status);
        var apply = new Button { Content = "Aplicar configurações", Margin = new Thickness(0, 12, 0, 0), IsDefault = true }; panel.Children.Add(apply);

        pianoProbe ??= ct => WslMusicAnalysisService.CheckPianoAvailabilityAsync(ct);
        var probeCts = new CancellationTokenSource();
        var closed = false;
        Closed += (_, _) => { closed = true; probeCts.Cancel(); probeCts.Dispose(); };
        var pianoCheckTask = pianoProbe(probeCts.Token);
        _ = pianoCheckTask.ContinueWith(task =>
        {
            if (closed || task.IsCanceled || task.IsFaulted) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (closed) return;
                var check = task.Result;
                if (!check.Available || (string)instrument.SelectedItem == "piano_transcription")
                    pianoStatus.Text = check.Message;
            });
        }, TaskScheduler.Default);
        instrument.SelectionChanged += (_, _) =>
        {
            if (pianoCheckTask.IsCompletedSuccessfully && (!pianoCheckTask.Result.Available || (string)instrument.SelectedItem == "piano_transcription"))
                pianoStatus.Text = pianoCheckTask.Result.Message;
        };

        static double Read(TextBox box) => double.Parse(box.Text.Replace(',', '.'), CultureInfo.InvariantCulture);
        apply.Click += async (_, _) =>
        {
            KaraokeDetectionSettings candidate;
            try
            {
                candidate = new KaraokeDetectionSettings((string)chords.SelectedItem, Read(duration), merge.IsChecked == true,
                    (string)voice.SelectedItem, Read(confidence), Read(resolution) / 1000, Read(min), Read(max), (string)instrument.SelectedItem,
                    noteConfig with { OnsetThreshold = Read(onset), FrameThreshold = Read(frame), MinimumNoteLengthMs = Read(minimum), MinimumFrequencyHz = Read(low), MaximumFrequencyHz = Read(high) },
                    (string)rhythmSource.SelectedItem, dbn.IsChecked == true, (string)mixPolicy.SelectedItem,
                    vocalMono.IsChecked == true || vocalFitLyrics.IsChecked == true, vocalFitLyrics.IsChecked == true,
                    octave.IsChecked == true, secondary.IsChecked == true, Read(snap) / 1000, Read(chordOffset),
                    (string)vocabulary.SelectedItem).Validate();
            }
            catch (Exception error) when (error is FormatException or OverflowException)
            {
                status.Text = error.Message;
                return;
            }

            if (candidate.InstrumentNoteEngine == "piano_transcription")
            {
                apply.IsEnabled = false;
                try
                {
                    var check = await pianoCheckTask;
                    if (closed) return;
                    if (!check.Available)
                    {
                        status.Text = check.Message;
                        pianoStatus.Text = check.Message;
                        return;
                    }
                }
                catch (OperationCanceledException) { return; }
                finally { if (!closed) apply.IsEnabled = true; }
            }

            Result = candidate;
            DialogResult = true;
        };
    }
}
