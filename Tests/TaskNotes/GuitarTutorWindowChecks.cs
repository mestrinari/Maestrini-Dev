using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Knowledge;
using MaestriniDev.Services.MusicTutor.Rhythm;
using MaestriniDev.Windows;
using MaestriniDev.Windows.MusicStudio;

internal static class GuitarTutorWindowChecks
{
    internal static void Run(Action<bool, string> check, Action<Task> wait)
    {
        CheckTheme(check);
        var window = new GuitarTutorWindow();
        try
        {
            var tabs = (TabControl)window.FindName("MainTabs");
            var rhythmLoop = (CheckBox)window.FindName("BeatPreviewLoop");
            var tunerPanel = (DockPanel)((TabItem)tabs.Items[0]).Content;
            var tunerSettings = tunerPanel.Children.OfType<Expander>().Single();
            check(rhythmLoop.Foreground is SolidColorBrush { Color: var loopColor } && loopColor == Colors.White
                && tunerSettings.Foreground is SolidColorBrush { Color: var settingsColor } && settingsColor == Colors.White,
                "Guitar Tutor checkboxes and expander captions use white text inside dark tabs");

            var exportJson = (Button)window.FindName("ExportTranscriptionJsonButton");
            var exportXml = (Button)window.FindName("ExportMusicXmlButton");
            var exportPdf = (Button)window.FindName("ExportPdfButton");
            var askTutor = (Button)window.FindName("AskTutorButton");
            var analyze = (Button)window.FindName("AnalyzeButton");
            var speak = (Button)window.FindName("SpeakFeedbackButton");
            var notes = (DataGrid)window.FindName("TranscriptionGrid");
            var feedback = (TextBox)window.FindName("TutorFeedbackBox");

            window.SelectAudio("primeiro.wav");
            var result = new MusicAnalysisResult("1.0", 44100, 1, null, null, [],
                new TranscriptionResult("basic_pitch", 100, [new(0, 0.4, 60, "C4", 0.8)]));
            window.SetAnalysis(result, MusicSessionSummarizer.BuildPayload(result));
            check(notes.Items[0] is TranscriptionNoteEdit { Note: "C4" } && exportJson.IsEnabled && exportXml.IsEnabled && exportPdf.IsEnabled && askTutor.IsEnabled,
                "The analyzed WAV shows notes and enables export and tutor feedback");
            feedback.Text = "Orientação do áudio anterior";

            window.SelectAudio("segundo.wav");
            check(analyze.IsEnabled && !exportJson.IsEnabled && !exportXml.IsEnabled && !exportPdf.IsEnabled
                && !askTutor.IsEnabled && !speak.IsEnabled,
                "Selecting another WAV requires fresh analysis before export or feedback");
            check(notes.Items.Count == 0 && feedback.Text.Length == 0,
                "Selecting another WAV clears the previous transcription and feedback");
            var mode = (ComboBox)window.FindName("ModeBox");
            check(mode.Items.OfType<ComboBoxItem>().Any(item => Equals(item.Tag, "piano")),
                "The analysis selector offers piano transcription");
            var piano = result with
            {
                Transcription = new(TranscriptionResult.PianoEngine, 100, [new(0, 0.5, 69, "A4", 0.7, 89)])
            };
            window.SetAnalysis(piano, MusicSessionSummarizer.BuildPayload(piano));
            check(notes.Items[0] is TranscriptionNoteEdit { Note: "A4" } && exportJson.IsEnabled && exportXml.IsEnabled && exportPdf.IsEnabled,
                "Piano results appear in the transcription tab and enable all three exports");
            var editedRow = (TranscriptionNoteEdit)notes.Items[0];
            editedRow.Midi = "72";
            var edited = window.ReadEditedTranscription();
            check(edited?.Transcription?.Notes is [{ Midi: 72, Note: "C5" }],
                "Export reads edited grid data using the updated pitch");
            editedRow.End = "-1";
            check(window.ReadEditedTranscription() is null,
                "The grid blocks export when an edited interval is invalid");
            editedRow.End = "0.5";
            var add = (Button)window.FindName("AddTranscriptionNoteButton");
            var remove = (Button)window.FindName("RemoveTranscriptionNoteButton");
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(notes.Items.Count == 2 && window.ReadEditedTranscription()?.Transcription?.Notes.Count == 2,
                "Adding a note makes it available to the exporters");
            remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(notes.Items.Count == 1, "Removing the selected note updates the editable transcription");
            var undo = (Button)window.FindName("UndoTranscriptionButton");
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(notes.Items.Count == 2, "Undo restores the removed note");
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(notes.Items.Count == 1 && window.ReadEditedTranscription()?.Transcription?.Notes[0].Midi == 72,
                "Undo of insertion preserves the earlier transcription edit");

            var figureRow = (TranscriptionNoteEdit)notes.Items[0];
            check(window.ApplyFigureChoice(figureRow, "eighth") && figureRow.Figure == "eighth" && figureRow.End == "0.25"
                && notes.Columns.OfType<DataGridTemplateColumn>().Any(column => Equals(column.Header, "Figura")),
                "The figure selector updates the row duration and uses a combo-box template");
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(((TranscriptionNoteEdit)notes.Items[0]).End == "0.5",
                "Undo restores the duration from before the figure choice");

            var xmlButton = (Button)window.FindName("GenerateMusicXmlButton");
            var xmlEditor = (TextBox)window.FindName("MusicXmlEditor");
            var voices = (TextBox)window.FindName("TranscriptionVoiceCountBox");
            ((TranscriptionNoteEdit)notes.Items[0]).Voice = "2";
            check(window.ReadEditedTranscription() is null, "The voice count rejects notes in undeclared voices");
            voices.Text = "2";
            var selectedNote = (TranscriptionNoteEdit)notes.Items[0];
            notes.SelectedItem = selectedNote;
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(notes.Items[1] == selectedNote && notes.Items[0] is TranscriptionNoteEdit addedNote
                && addedNote.Start == selectedNote.Start && addedNote.End == selectedNote.End,
                "A new note is inserted immediately above the selection and copies its interval");
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            selectedNote = (TranscriptionNoteEdit)notes.Items[0];
            notes.SelectedItem = selectedNote;
            var addRest = (Button)window.FindName("AddTranscriptionRestButton");
            addRest.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(notes.Items[0] is TranscriptionNoteEdit { IsRest: true, Voice: "1" } addedRest
                && addedRest.Start == selectedNote.Start && window.ReadEditedTranscription()?.Transcription?.Notes.Any(note => note.IsRest) == true,
                "An inserted pause uses the selected interval and a free voice");
            undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            xmlButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(xmlEditor.Text.Contains("<voice>2</voice>") && !xmlEditor.IsReadOnly,
                "The MusicXML tab generates editable XML with the configured voice");

            var startPdf = (TextBox)window.FindName("PdfStartBox");
            startPdf.Text = "2";
            check(window.BuildEditedPdf() is null, "A PDF starting after the last note is rejected");
            startPdf.Text = "0,1";
            var expectedPdf = window.BuildEditedPdf();
            var livePdf = window.CreatePdfRender(commit: false, _ => { })?.Invoke();
            check(expectedPdf is { Length: > 0 } && livePdf is not null && expectedPdf.SequenceEqual(livePdf),
                "Live preview and export generate identical PDFs for the current editor settings");
            startPdf.Clear();
            var quantizeBox = (ComboBox)window.FindName("InputQuantizationBox");
            check(window.CaptureInputQuantizer() is null, "Automatic quantization leaves other analysis modes unchanged");
            quantizeBox.SelectedItem = quantizeBox.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, "8"));
            var capturedQuantizer = window.CaptureInputQuantizer();
            quantizeBox.SelectedIndex = 0;
            var quantized = capturedQuantizer?.Invoke(piano with
            {
                Transcription = piano.Transcription! with { Notes = [new(0.12, 0.37, 69, "A4", 0.7, 89)] }
            });
            check(quantized?.Transcription is { Quantization: 8, Notes: [{ StartSeconds: 0, EndSeconds: 0.25 }] },
                "Analysis captures the quantization selection before the worker returns");
            var totalSystems = (TextBox)window.FindName("ScoreTotalSystemsBox");
            totalSystems.Text = "0";
            check(window.BuildEditedPdf() is null, "An invalid total system count blocks the preview");
            totalSystems.Text = "1";
            check(window.BuildEditedPdf() is { Length: > 0 }, "The PDF preview accepts an explicit system count");
            totalSystems.Clear();
            var exportInput = piano with
            {
                Transcription = piano.Transcription! with { Notes = [new(0.12, 0.37, 69, "A4", 0.7, 89)] }
            };
            quantizeBox.SelectedItem = quantizeBox.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, "8"));
            var snappedXml = window.BuildConfiguredMusicXml(exportInput);
            quantizeBox.SelectedItem = quantizeBox.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, ""));
            var originalXml = window.BuildConfiguredMusicXml(exportInput);
            check(snappedXml != originalXml && exportInput.Transcription!.Notes[0].StartSeconds == 0.12,
                "MusicXML uses the current export grid and leaves the transcription unchanged");
            CheckBatchFigures(window, piano, check);
            var grandStaff = (CheckBox)window.FindName("AutoPianoStavesBox");
            var pianoRange = piano with
            {
                Transcription = piano.Transcription! with
                {
                    Notes = [new(0, 0.25, 60, "C4", 0.7), new(0.25, 0.5, 67, "G4", 0.7)]
                }
            };
            check(window.BuildConfiguredMusicXml(pianoRange).Contains("<staves>2</staves>"),
                "Piano export automatically uses two staves for a mixed register");
            grandStaff.IsChecked = false;
            check(!window.BuildConfiguredMusicXml(pianoRange).Contains("<staves>2</staves>"),
                "The piano notation option can preserve a one-staff export");
            grandStaff.IsChecked = true;
            CheckStereoGuitar(window, check, wait);
            CheckStemTransport(window, check);
            CheckRhythm(window, check, wait);
            CheckPracticePreset(window, check, wait);
            CheckLoudness(window, check, wait);
            CheckStructure(window, check, wait);
            CheckAnalysisReport(window, check, wait);
            CheckCheckpoint(window, check, wait);
            CheckRhythmEnvironment(window, check, wait);
            CheckKnowledgeAndAiLab(window, piano, check, wait);
        }
        finally
        {
            window.Close();
        }
        CheckMusicStudioWorkspace(check, wait);
        PetVoiceStudioChecks.Run(check, wait);
    }

    private static void CheckBatchFigures(GuitarTutorWindow window, MusicAnalysisResult basis, Action<bool, string> check)
    {
        var input = basis with
        {
            Transcription = basis.Transcription! with
            {
                Notes = [new(0, 0.3, 60, "C4", 0.8), new(0.5, 0.8, 64, "E4", 0.8), new(0.9, 1, 67, "G4", 0.8)]
            }
        };
        window.SetAnalysis(input, MusicSessionSummarizer.BuildPayload(input));
        var grid = (DataGrid)window.FindName("TranscriptionGrid");
        var selectAll = (Button)window.FindName("SelectAllTranscriptionRowsButton");
        var figure = (ComboBox)window.FindName("BatchTranscriptionFigureBox");
        var apply = (Button)window.FindName("ApplyBatchTranscriptionFigureButton");
        var undo = (Button)window.FindName("UndoTranscriptionButton");

        check(grid.SelectionMode == DataGridSelectionMode.Extended && !apply.IsEnabled,
            "The transcription grid supports extended selection and requires selected rows for batch edits");
        grid.SelectedItems.Add(grid.Items[0]);
        grid.SelectedItems.Add(grid.Items[1]);
        figure.SelectedValue = "eighth";
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var rows = grid.Items.OfType<TranscriptionNoteEdit>().ToArray();
        check(rows[0] is { Figure: "eighth", End: "0.25" } && rows[1] is { Figure: "eighth", End: "0.75" }
            && rows[2].Figure.Length == 0, "Batch figure changes recalculate only the selected rows");

        undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        rows = grid.Items.OfType<TranscriptionNoteEdit>().ToArray();
        check(rows[0].End == "0.3" && rows[1].End == "0.8" && !undo.IsEnabled,
            "One undo restores both durations in a batch");

        selectAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(grid.SelectedItems.Count == 3 && apply.IsEnabled, "Select all includes every note row");
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(rows.All(row => row.Figure.Length == 0) && !undo.IsEnabled,
            "A figure that exceeds the audio on one selected row leaves the entire batch unchanged");

        figure.SelectedValue = "32nd";
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(rows.All(row => row.Figure == "32nd"), "A valid figure applies to every selected row");
    }

    private static void CheckStereoGuitar(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var list = (ListBox)window.FindName("StemsListBox");
        var button = (Button)window.FindName("SplitGuitarStereoButton");
        check(!button.IsEnabled, "Stereo guitar requires a guitar stem");
        var suggest = (Button)window.FindName("SuggestGuitarReferencesButton");
        check(!suggest.IsEnabled, "Guided guitar reference discovery requires a guitar stem");
        var stereoMode = (ComboBox)window.FindName("GuitarStereoModeBox");
        check(stereoMode.SelectedItem is ComboBoxItem { Content: "Reduzir centro" } && Equals(stereoMode.SelectedValue, "center"),
            "The guitar split defaults to reducing shared center material");
        var guitar = new StemFileInfo("guitar", "guitar.wav", "guitar.wav");
        list.ItemsSource = new[] { guitar };
        list.SelectedItem = guitar;
        var left = new StemFileInfo(StereoGuitarSeparation.LeftName, "left.wav", "left.wav");
        var right = new StemFileInfo(StereoGuitarSeparation.RightName, "right.wav", "right.wav");
        check(button.IsEnabled, "A guitar stem enables the stereo split");
        check(suggest.IsEnabled && stereoMode.Items.OfType<ComboBoxItem>()
                .Any(item => Equals(item.Content, "Guiada por referências A/B")),
            "A guitar stem enables reference discovery and exposes guided separation");
        check(stereoMode.Items.OfType<ComboBoxItem>().Any(item => Equals(item.Content, "BANQUET · teste A/B (CPU)"))
            && ((TextBox)window.FindName("BanquetDuration")).Text == "20",
            "BANQUET is an optional CPU comparison with a bounded default excerpt");
        wait(window.SplitGuitarStereoAsync((_, _) => [left, right]));
        check(list.Items.Count == 3 && list.Items.Contains(guitar) && Equals(list.SelectedItem, left)
            && ((Button)window.FindName("UseSelectedStemButton")).IsEnabled,
            "The guitar split keeps the original and exposes candidates through the normal stem actions");
        var alternate = left with { Name = left.Name + " [variado]" };
        wait(window.SplitGuitarStereoAsync((_, _) => [alternate, right]));
        check(list.Items.Contains(left) && list.Items.Contains(alternate) && list.Items.Count == 4,
            "Guitar candidates with different settings remain available for comparison");
        var preset = (Button)window.FindName("DemucsDetailedPresetButton");
        var originalShifts = window.AiParameters.DemucsShifts;
        var originalOverlap = window.AiParameters.DemucsOverlap;
        var originalSegment = window.AiParameters.DemucsSegmentSeconds;
        preset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(window.AiParameters.DemucsShifts == "2" && window.AiParameters.DemucsOverlap == "0.35"
            && window.AiParameters.DemucsSegmentSeconds.Length == 0, "A Demucs preset fills editable worker inputs");
        window.AiParameters.DemucsShifts = originalShifts;
        window.AiParameters.DemucsOverlap = originalOverlap;
        window.AiParameters.DemucsSegmentSeconds = originalSegment;
        list.ItemsSource = null;
    }

    private static void CheckStemTransport(GuitarTutorWindow window, Action<bool, string> check)
    {
        var list = (ListBox)window.FindName("StemsListBox");
        var slider = (Slider)window.FindName("StemTimeSlider");
        var time = (TextBlock)window.FindName("StemTimeText");
        var folder = Directory.CreateTempSubdirectory("panda-stem-transport-");
        try
        {
            var path = Path.Combine(folder.FullName, "stem.wav");
            using (var writer = new NAudio.Wave.WaveFileWriter(path, new NAudio.Wave.WaveFormat(8000, 16, 1)))
            {
                var second = new byte[16000];
                for (var i = 0; i < 65; i++) writer.Write(second, 0, second.Length);
            }

            var stem = new StemFileInfo("guitar", path, path);
            var candidates = new[] { stem, stem with { Name = StereoGuitarSeparation.LeftName } };
            var mixer = new StemMixerWindow(candidates);
            try
            {
                var tracks = (ItemsControl)mixer.FindName("TracksList");
                var transport = (Slider)mixer.FindName("PositionSlider");
                check(tracks.Items.Count == 2 && transport.Maximum == 65,
                    "The mixer opens all available stems on a shared timeline without starting playback");
                check(Equals(((ComboBox)mixer.FindName("PlaybackBufferMode")).SelectedValue, "200")
                    && Equals(((ComboBox)mixer.FindName("DeviceLatencyMode")).SelectedValue, "default"),
                    "Mixer buffer and driver selectors preserve the established playback defaults");
                transport.Value = 63;
                check(((TextBlock)mixer.FindName("TimeText")).Text == "1:03 / 1:05",
                    "The mixer can choose its starting position before opening an audio device");
            }
            finally
            {
                mixer.Close();
            }

            var saved = new StemMixerSession(1, [new StemTrackState(stem.Name, path, true, false, false,
                -3, 0.5f, 4, 40, 2)], -8, 12, false, 400, "stable", new StemLoopRegion(5, 38),
                RepeatLoop: false, LoopEndsAtMixEnd: true, Export: new StemExportSettings(true, StemMixdown.Encoding.Pcm24, -3));
            var reopened = new StemMixerWindow(saved);
            try
            {
                var position = (Slider)reopened.FindName("PositionSlider");
                check(position.Value == 12 && position.Maximum == 38 && ((Slider)reopened.FindName("MasterVolume")).Value == -8
                    && Equals(((ComboBox)reopened.FindName("PlaybackBufferMode")).SelectedValue, "400"),
                    "The WPF mixer restores the saved playhead, edited duration and playback controls");
                check(((CheckBox)reopened.FindName("LoopEnabledBox")).IsChecked == false
                    && ((TextBox)reopened.FindName("LoopStartBox")).Text == "5"
                    && ((TextBox)reopened.FindName("LoopEndBox")).Text.Length == 0
                    && ((Button)reopened.FindName("ExportMixButton")).IsEnabled,
                    "The mixer restores explicit and automatic markers with repeat turned off");
                check(Equals(((ComboBox)reopened.FindName("MixdownRangeBox")).SelectedValue, "loop")
                    && Equals(((ComboBox)reopened.FindName("MixdownEncodingBox")).SelectedValue, "24")
                    && Equals(((ComboBox)reopened.FindName("MixdownNormalizeBox")).SelectedValue, "-3"),
                    "The mixer restores the saved excerpt and PCM encoding choices");
                var waveformTool = (ComboBox)reopened.FindName("WaveformToolBox");
                check(Equals(waveformTool.SelectedValue, "seek") && waveformTool.Items.Count == 5,
                    "The waveform defaults to seeking and offers separate cut and loop markers");
            }
            finally { reopened.Close(); }

            list.ItemsSource = new[] { stem, stem with { Name = "ausente", WindowsPath = path + ".missing" } };
            list.SelectedIndex = 0;
            check(slider.IsEnabled && slider.Maximum == 65 && time.Text == "0:00 / 1:05",
                "Selecting a stem exposes its actual WAV duration before playback");
            slider.Value = 63;
            check(time.Text == "1:03 / 1:05", "Seeking while stopped displays the chosen stem position");
            list.SelectedIndex = 1;
            check(!slider.IsEnabled && slider.Value == 0 && slider.Maximum == 0,
                "Changing to an unavailable stem clears the previous duration and seek point");
        }
        finally
        {
            list.ItemsSource = null;
            folder.Delete(recursive: true);
        }
    }

    private static void CheckRhythm(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var results = (TextBox)window.FindName("RhythmResultsBox");
        var summary = (TextBlock)window.FindName("RhythmSummaryText");
        var audioText = (TextBlock)window.FindName("RhythmAudioText");
        var pickAudio = (Button)window.FindName("RhythmPickAudioButton");
        var cancel = (Button)window.FindName("CancelButton");
        var analyze = (Button)window.FindName("RhythmAnalyzeButton");
        var guide = (Button)window.FindName("ExportBeatGuideButton");
        var listen = (Button)window.FindName("PlayBeatGuideButton");
        var stopListening = (Button)window.FindName("StopBeatGuideButton");
        var pause = (Button)window.FindName("PauseBeatGuideButton");
        var playbackPosition = (TextBlock)window.FindName("BeatPreviewPositionText");
        var markStart = (Button)window.FindName("MarkBeatPreviewStartButton");
        var markEnd = (Button)window.FindName("MarkBeatPreviewEndButton");
        var countIn = (CheckBox)window.FindName("BeatPreviewCountIn");
        var start = (Slider)window.FindName("BeatPreviewStart");
        var volume = (Slider)window.FindName("BeatPreviewClickVolume");
        var speed = (ComboBox)window.FindName("BeatPreviewSpeed");
        var loop = (CheckBox)window.FindName("BeatPreviewLoop");
        var end = (Slider)window.FindName("BeatPreviewEnd");
        check(pickAudio.IsEnabled && audioText.Text.Contains("segundo.wav"),
            "Rhythm tab exposes an audio picker button and displays the selected audio");
        check(!guide.IsEnabled && !listen.IsEnabled && !stopListening.IsEnabled,
            "Click export and preview require detected beats");
        var rhythm = new RhythmAnalysis(2, 2, [new(0, true, null)],
            [new(0, 2, 120, 120, 1, 4, TempoTrend.Stable)], [new(0, 2, 4, 4, 0.75)]);

        wait(window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Direct, (path, weights, source, _) =>
        {
            check(path == "segundo.wav" && weights == "local.ckpt" && source == BeatSource.Direct,
                "The rhythm action receives the selected audio, checkpoint and source");
            return Task.FromResult<(RhythmAnalysis, bool, string?)>((rhythm, true, null));
        }));
        check(results.Text.Contains("BPM") && results.Text.Contains("4/4")
            && summary.Text.Contains("cache") && window.ScoreRhythm == rhythm, "Rhythm results show tempo, meter and cache status");

        check(guide.IsEnabled && listen.IsEnabled && !stopListening.IsEnabled,
            "A successful rhythm result enables export and playback without starting playback");
        check(countIn.IsEnabled && countIn.IsChecked == false, "Count-in is available but stays off by default");
        countIn.IsChecked = true;
        check(!pause.IsEnabled && pause.Content is "Pausar prévia" && playbackPosition.Text.Length == 0 && !markStart.IsEnabled && !markEnd.IsEnabled,
            "Pause and the position display stay idle until click playback starts");
        check(start.IsEnabled && start.Maximum > 1 && volume.IsEnabled && volume.Value == 80,
            "An analysis opens the preview range and exposes the default click volume");
        check(loop.IsEnabled && loop.IsChecked == false && !end.IsEnabled && end.Value == 2,
            "Looping is optional and defaults to the end of the analyzed recording");
        loop.IsChecked = true;
        check(end.IsEnabled, "Selecting repeat enables the B marker");
        end.Value = 1.5;
        check(window.ApplyBeatPreviewMarker(markStart: true, seconds: 0.4)
            && window.ApplyBeatPreviewMarker(markStart: false, seconds: 1.1)
            && start.Value == 0.4 && end.Value == 1.1 && loop.IsChecked == true,
            "Marking positions fills the next preview range and keeps repeat enabled");
        check(!window.ApplyBeatPreviewMarker(markStart: false, seconds: 0.42)
            && end.Value == 1.1, "An invalid end marker leaves the previous range intact");
        check(speed.IsEnabled && speed.SelectedIndex == 0 && speed.Items.Count == 4,
            "Practice exposes the original and three slower preview speeds");
        start.Value = 1;

        var bpm = (TextBox)window.FindName("ScoreBpmBox");
        var meter = (TextBox)window.FindName("ScoreMeterBox");
        var transcription = new TranscriptionResult("basic_pitch", 0, [new(0, 1.5, 60, "C4", 1)]);
        bpm.Text = "96";
        meter.Text = "6/8";
        var manual = window.GetExportRhythm(transcription);
        check(manual?.Tempo.Single().StartBpm == 96 && manual.Meter.Single().Numerator == 6
            && window.ScoreRhythm == rhythm, "The export uses the manual values while retaining the detected rhythm");

        window.SelectAudio("terceiro.wav");
        check(!guide.IsEnabled && !listen.IsEnabled && !stopListening.IsEnabled,
            "Switching audio disables the click guide and preview until analysis completes");
        check(!countIn.IsEnabled && countIn.IsChecked == true,
            "Switching audio makes count-in unavailable until analysis and retains the preference");
        check(!loop.IsEnabled && loop.IsChecked == false && end.Value == 0 && !end.IsEnabled,
            "Switching the audio clears the previous A/B markers");
        check(!start.IsEnabled && start.Value == 0 && !volume.IsEnabled && !speed.IsEnabled,
            "Switching audio clears the previous preview start");
        check(bpm.Text.Length == 0 && meter.Text.Length == 0 && window.GetExportRhythm(transcription) is null,
            "Changing the audio clears manual timing overrides");
        check(results.Text.Length == 0 && !summary.Text.Contains("cache") && window.ScoreRhythm is null,
            "Selecting another file clears the rhythm result and cache status");

        var pending = window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Hpss, async (_, _, _, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return (rhythm, false, null);
        });
        check(cancel.IsEnabled && !analyze.IsEnabled, "Rhythm analysis uses the shared cancellation control");
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        wait(pending);
        check(analyze.IsEnabled && !cancel.IsEnabled && results.Text.Length == 0 && summary.Text.Contains("cancelada"),
            "Canceling rhythm analysis leaves the controls ready and the result empty");

        var finished = new TaskCompletionSource<(RhythmAnalysis, bool, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Direct, (_, _, _, _) => finished.Task);
        window.SelectAudio("quarto.wav");
        finished.SetResult((rhythm, true, null));
        wait(stale);
        check(results.Text.Length == 0 && !summary.Text.Contains("cache") && window.ScoreRhythm is null,
            "A result finishing after an audio change does not appear");

        MaestriniDev.Services.Media.MediaConversionRequest? capturedRequest = null;
        wait(window.PickRhythmAudioAsync("faixa.mp3", (req, _) =>
        {
            capturedRequest = req;
            return Task.FromResult("faixa-convertida.wav");
        }));
        check(capturedRequest is { OutputExtension: "wav", ExtractAudioOnly: true, SampleRateHz: 44100 }
            && audioText.Text.Contains("faixa.mp3")
            && analyze.IsEnabled && pickAudio.IsEnabled,
            "Rhythm audio picker converts non-WAV audio to WAV and enables rhythm analysis");
        window.SelectAudio("quarto.wav");
    }

    private static void CheckPracticePreset(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("panda-practice-test-");
        try
        {
            var path = System.IO.Path.Combine(folder.FullName, "ensaio.wav");
            System.IO.File.WriteAllText(path, "conteúdo");
            var store = new PracticePresetStore(System.IO.Path.Combine(folder.FullName, "presets"));
            var names = (ComboBox)window.FindName("PracticePresetNames");
            var save = (Button)window.FindName("SavePracticePresetButton");
            var load = (Button)window.FindName("LoadPracticePresetButton");
            var list = (Button)window.FindName("ListPracticePresetsButton");
            var rename = (Button)window.FindName("RenamePracticePresetButton");
            var delete = (Button)window.FindName("DeletePracticePresetButton");
            var export = (Button)window.FindName("ExportPracticeBackupButton");
            var import = (Button)window.FindName("ImportPracticeBackupButton");
            var backup = System.IO.Path.Combine(folder.FullName, "backup.json");
            var start = (Slider)window.FindName("BeatPreviewStart");
            var end = (Slider)window.FindName("BeatPreviewEnd");
            var loop = (CheckBox)window.FindName("BeatPreviewLoop");
            var countIn = (CheckBox)window.FindName("BeatPreviewCountIn");
            var speed = (ComboBox)window.FindName("BeatPreviewSpeed");
            var volume = (Slider)window.FindName("BeatPreviewClickVolume");
            var status = (TextBlock)window.FindName("PracticePresetStatus");
            window.SelectAudio(path);
            check(!save.IsEnabled && !load.IsEnabled, "Practice preset controls need an analysis for the current WAV");
            check(export.IsEnabled && import.IsEnabled, "Backup works for a selected audio before analysis");
            wait(window.ListPracticePresetsAsync(store));
            check(list.IsEnabled && names.Items.Count == 0 && status.Text.Contains("não há ajuste"),
                "Listing an audio without saved settings displays an empty catalog before analysis");

            var stored = new PracticePreset(PracticePreset.CurrentVersion, 0.5, 2, true, 75, 35) { CountIn = true };
            wait(store.SaveAsync(path, stored, CancellationToken.None));
            names.Text = "Nome em edição";
            countIn.IsChecked = false;
            wait(window.ListPracticePresetsAsync(store));
            check(names.Items.Count == 1 && names.Items.Contains("Padrão") && names.Text == "Nome em edição"
                && status.Text.Contains("1 ajuste") && !load.IsEnabled && countIn.IsChecked == false,
                "Listing discovers saved presets and preserves the draft name and playback settings");
            names.Text = "Padrão";


            var rhythm = new RhythmAnalysis(2, 4, [new(0, true, null)], [], []);
            wait(window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Direct,
                (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((rhythm, false, null))));
            start.Value = 0.5;
            end.Value = 2;
            loop.IsChecked = true;
            countIn.IsChecked = true;
            speed.SelectedIndex = 2;
            volume.Value = 35;
            wait(window.SavePracticePresetAsync(store));
            check(save.IsEnabled && status.Text.Contains("salvo"), "The current practice settings are saved after analysis");

            start.Value = 0;
            end.Value = 4;
            loop.IsChecked = false;
            countIn.IsChecked = false;
            speed.SelectedIndex = 0;
            volume.Value = 80;
            wait(window.LoadPracticePresetAsync(store));
            check(start.Value == 0.5 && end.Value == 2 && loop.IsChecked == true
                && speed.SelectedIndex == 2 && volume.Value == 35 && status.Text.Contains("carregado"),
                "Loading the preset restores the markers, repeat, speed and click volume together");

            check(countIn.IsChecked == true, "Loading the preset restores the enabled count-in");

            names.Text = "Solo";
            countIn.IsChecked = false;
            start.Value = 1;
            speed.SelectedIndex = 3;
            wait(window.SavePracticePresetAsync(store));
            check(names.Items.Count == 2 && names.Text == "Solo" && status.Text.Contains("Solo"),
                "Saving a named practice adjustment adds it alongside the default");
            names.SelectedItem = "Padrão";
            wait(window.LoadPracticePresetAsync(store));
            check(start.Value == 0.5 && speed.SelectedIndex == 2, "Selecting Padrão restores the original settings");
            names.SelectedItem = "Solo";
            wait(window.LoadPracticePresetAsync(store));
            check(start.Value == 1 && speed.SelectedIndex == 3, "Selecting Solo restores its independent preview settings");
            check(countIn.IsChecked == false, "Loading a preset with count-in disabled clears the current selection");

            check(rename.IsEnabled && delete.IsEnabled, "A selected saved preset opens management actions");
            wait(window.ExportPracticeBackupAsync(store, backup));
            check(System.IO.File.Exists(backup) && status.Text.Contains("2 ajuste"),
                "The window exports all saved presets in a single backup");
            wait(window.RenamePracticePresetAsync(store, "Solo", "Padrão"));
            check(names.Items.Count == 2 && names.Text == "Solo" && status.Text.Contains("Já existe"),
                "A conflicting rename leaves the selected preset in place");
            wait(window.RenamePracticePresetAsync(store, "Solo", "Refrão"));
            check(names.Items.Count == 2 && names.Text == "Refrão" && status.Text.Contains("renomeado"),
                "Renaming refreshes the saved list and selects the updated name");
            wait(window.DeletePracticePresetAsync(store, "Refrão"));
            check(names.Items.Count == 1 && names.Text == "Padrão" && status.Text.Contains("excluído")
                && start.Value == 1 && speed.SelectedIndex == 3,
                "Deleting a saved preset keeps the current in-memory preview settings");
            wait(window.ImportPracticeBackupAsync(store, backup));
            check(names.Items.Count == 2 && names.Items.Contains("Solo") && status.Text.Contains("1 ajuste(s) importado(s)")
                && start.Value == 1 && speed.SelectedIndex == 3,
                "Restoring a backup refreshes the names without applying new playback settings");

            window.SelectAudio("outro.wav");
            check(list.IsEnabled && names.Items.Count == 0, "Switching audio leaves the list action available and clears old entries");
            check(!save.IsEnabled && !load.IsEnabled && status.Text.Length == 0 && names.Items.Count == 0 && !rename.IsEnabled && !delete.IsEnabled,
                "Switching audio clears the preset status and waits for the new rhythm");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void CheckLoudness(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var label = (TextBlock)window.FindName("LoudnessText");
        var cancel = (Button)window.FindName("CancelButton");
        var measure = (Button)window.FindName("LoudnessButton");
        window.SelectAudio("loudness.wav");
        wait(window.MeasureLoudnessAsync((path, _) =>
        {
            check(path == "loudness.wav", "The loudness worker receives the selected audio");
            return Task.FromResult((new AudioLoudness(1, 1, -15, -3), true));
        }));
        check(label.Text.Contains("LUFS") && label.Text.Contains("dBFS") && label.Text.Contains("cache"),
            "The loudness result shows LUFS, sample peak and cache status");

        var pending = window.MeasureLoudnessAsync(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return (new AudioLoudness(1, 1, -15, -3), false);
        });
        check(cancel.IsEnabled && !measure.IsEnabled, "Loudness uses the shared cancellation control");
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        wait(pending);
        check(label.Text.Contains("cancelada") && measure.IsEnabled, "Canceling loudness leaves the window ready");

        window.SelectAudio("outro.wav");
        check(label.Text.Length == 0, "Changing audio clears loudness");
    }

    private static void CheckAnalysisReport(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var export = (Button)window.FindName("ExportAnalysisReportButton");
        var status = (TextBlock)window.FindName("AnalysisReportStatus");
        var folder = System.IO.Directory.CreateTempSubdirectory("panda-report-");
        try
        {
            var destination = System.IO.Path.Combine(folder.FullName, "report.json");

            window.SelectAudio("stem-percussao.wav");
            check(!export.IsEnabled, "A new stem has no analysis report to export");
            wait(window.MeasureLoudnessAsync((_, _) => Task.FromResult((new AudioLoudness(1, 10, -15, -3), false))));
            check(export.IsEnabled, "Loudness alone enables report export");
            wait(window.AnalyzeStructureAsync((_, _) =>
                Task.FromResult((new StructureEstimate(1, "msaf-foote", 10, [5]), false))));
            wait(window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Hpss, (_, _, _, _) =>
                Task.FromResult<(RhythmAnalysis, bool, string?)>((new(2, 10, [new(0.5, true, null)], [], []), false, null))));
            wait(window.ExportAnalysisReportAsync(destination));
            using var json = JsonDocument.Parse(System.IO.File.ReadAllText(destination));
            var report = json.RootElement;
            check(status.Text.Contains(destination) && report.GetProperty("audioFile").GetString() == "stem-percussao.wav"
                && report.GetProperty("beatSource").GetString() == "hpss" && report.TryGetProperty("rhythm", out _)
                && report.TryGetProperty("structure", out _) && report.TryGetProperty("loudness", out _),
                "The report action combines completed analyses for the selected stem");

            window.SelectAudio("outro-stem.wav");
            check(!export.IsEnabled && status.Text.Length == 0, "Changing stems clears the previous report state");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void CheckStructure(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var results = (ListBox)window.FindName("StructureSections");
        var summary = (TextBlock)window.FindName("StructureSummary");
        var play = (Button)window.FindName("PlaySectionButton");
        var practice = (Button)window.FindName("PracticeSectionButton");
        var prepare = (Button)window.FindName("PrepareSectionLoopButton");
        var stopPreview = (Button)window.FindName("StopBeatGuideButton");
        var status = (TextBlock)window.FindName("StatusText");
        var tabs = (TabControl)window.FindName("MainTabs");
        var rhythmTab = (TabItem)window.FindName("RhythmTab");
        var start = (Slider)window.FindName("BeatPreviewStart");
        var end = (Slider)window.FindName("BeatPreviewEnd");
        var repeat = (CheckBox)window.FindName("BeatPreviewLoop");
        var button = (Button)window.FindName("StructureButton");
        var exportMarkers = (Button)window.FindName("ExportSectionLabelsButton");
        var exportStatus = (TextBlock)window.FindName("SectionExportStatus");
        var previousGroup = (Button)window.FindName("PreviousGroupSectionButton");
        var nextGroup = (Button)window.FindName("NextGroupSectionButton");
        var estimate = new StructureEstimate(2, "msaf-foote", 15, [5, 10])
        {
            Descriptors = [new double[24], Enumerable.Repeat(2d, 24).ToArray(), new double[24]]
        };
        window.SelectAudio("estrutura.wav");
        check(!exportMarkers.IsEnabled, "Structure markers require a completed estimate");
        check(!prepare.IsEnabled, "Preparing a loop requires a selected section");
        wait(window.AnalyzeStructureAsync((path, _) =>
        {
            check(path == "estrutura.wav", "Structure analysis uses the selected WAV or stem");
            return Task.FromResult((estimate, true));
        }));
        check(summary.Text.Contains("3 seções estimadas") && summary.Text.Contains("cache")
            && results.Items.Count == 3 && results.SelectedIndex == 0 && button.IsEnabled && play.IsEnabled,
            "Structure analysis lists estimated sections and selects the first playable interval");
        check(!previousGroup.IsEnabled && nextGroup.IsEnabled, "The first group occurrence only enables forward navigation");
        nextGroup.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(results.SelectedIndex == 2 && previousGroup.IsEnabled && !nextGroup.IsEnabled,
            "Forward group navigation skips other groups without wrapping");
        previousGroup.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(results.SelectedIndex == 0 && !previousGroup.IsEnabled && nextGroup.IsEnabled,
            "Backward group navigation returns to the previous occurrence");
        results.SelectedIndex = 1;
        check(!previousGroup.IsEnabled && !nextGroup.IsEnabled,
            "A group with a single occurrence has no navigation targets");
        results.SelectedIndex = 2;
        check(results.SelectedItem is GuitarTutorWindow.SectionChoice { Section: { StartSeconds: 10, EndSeconds: 15, Group: "A" } }
            && play.IsEnabled && practice.IsEnabled,
            "Selecting a repeated section keeps its group and enables preview and practice");

        var folder = System.IO.Directory.CreateTempSubdirectory("panda-labels-");
        try
        {
            var destination = System.IO.Path.Combine(folder.FullName, "secoes.txt");
            wait(window.ExportSectionLabelsAsync(destination));
            var lines = System.IO.File.ReadAllLines(destination);
            check(exportMarkers.IsEnabled && exportStatus.Text.Contains(destination)
                && lines.Length == 3 && lines[0].EndsWith("Seção 1 · grupo A") && lines[2].EndsWith("Seção 3 · grupo A"),
                "The structure export writes all visible regions even when only one region is selected");
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        var rhythm = new RhythmAnalysis(2, 14.9, [new(0, true, null)], [], []);
        var analyses = 0;
        var plays = 0;
        Task Play() { plays++; return Task.CompletedTask; }
        Task Analyze()
        {
            analyses++;
            return window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Direct,
                (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((rhythm, false, null)));
        }

        wait(window.PracticeSelectedSectionAsync(Analyze));
        check(prepare.IsEnabled && analyses == 1 && !stopPreview.IsEnabled && tabs.SelectedItem == rhythmTab
            && repeat.IsChecked == true && start.Value == 10 && end.Value == 14.9 && status.Text.Contains("Loop da seção pronto"),
            "Preparing a section analyzes missing rhythm and sets the clipped loop without opening playback");
        results.SelectedIndex = 0;
        wait(window.PracticeSelectedSectionAsync(Analyze));
        check(analyses == 1 && !stopPreview.IsEnabled && repeat.IsChecked == true && start.Value == 0 && end.Value == 5,
            "Preparing another section reuses the current rhythm and replaces the loop");
        results.SelectedIndex = 2;
        wait(window.PracticeSelectedSectionAsync(Analyze, Play));
        check(analyses == 1 && plays == 1 && tabs.SelectedItem == rhythmTab && repeat.IsChecked == true
            && start.Value == 10 && end.Value == 14.9,
            "Practice analyzes missing rhythm and uses the selected section, clipped to the analyzed duration");
        results.SelectedIndex = 1;
        wait(window.PracticeSelectedSectionAsync(Analyze, Play));
        check(analyses == 1 && plays == 2 && start.Value == 5 && end.Value == 10,
            "Practice reuses the current rhythm for another section");

        var shorter = new RhythmAnalysis(2, 10.01, [new(0, true, null)], [], []);
        wait(window.AnalyzeRhythmAsync("local.ckpt", BeatSource.Direct,
            (_, _, _, _) => Task.FromResult<(RhythmAnalysis, bool, string?)>((shorter, false, null))));
        results.SelectedIndex = 2;
        wait(window.PracticeSelectedSectionAsync(Analyze, Play));
        check(plays == 2 && repeat.IsChecked == false,
            "A section shorter than the minimum after clipping does not start a loop");

        var completion = new TaskCompletionSource<(StructureEstimate, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = window.AnalyzeStructureAsync((_, _) => completion.Task);
        window.SelectAudio("outra-estrutura.wav");
        completion.SetResult((estimate, true));
        wait(pending);
        check(results.Items.Count == 0 && summary.Text.Length == 0 && !play.IsEnabled && !practice.IsEnabled
            && !exportMarkers.IsEnabled && exportStatus.Text.Length == 0
            && !previousGroup.IsEnabled && !nextGroup.IsEnabled && !prepare.IsEnabled,
            "Late structure results cannot enable playback or label export after switching audio");

        var ungrouped = new StructureEstimate(1, "msaf-foote", 15, [5, 10]);
        wait(window.AnalyzeStructureAsync((_, _) => Task.FromResult((ungrouped, false))));
        results.SelectedIndex = 1;
        check(!previousGroup.IsEnabled && !nextGroup.IsEnabled,
            "Sections without similarity groups are not treated as repetitions");

        wait(window.AnalyzeStructureAsync((_, _) => Task.FromResult((estimate, true))));
        var waitingForRhythm = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queuedPractice = window.PracticeSelectedSectionAsync(() => waitingForRhythm.Task, Play);
        window.SelectAudio("terceira-estrutura.wav");
        waitingForRhythm.SetResult();
        wait(queuedPractice);
        check(plays == 2 && results.Items.Count == 0 && !practice.IsEnabled,
            "A practice request cannot start playback after the audio changes");
    }

    private static void CheckCheckpoint(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var label = (TextBlock)window.FindName("RhythmCheckpointCheckText");
        var verify = (Button)window.FindName("RhythmCheckCheckpointButton");
        var cancel = (Button)window.FindName("CancelButton");
        check(verify.IsEnabled, "Checkpoint verification is available on the window");
        wait(window.VerifyCheckpointAsync("local.ckpt", (path, _) =>
        {
            check(path == "local.ckpt", "The chosen checkpoint is passed to the diagnostic");
            return Task.FromResult(new BeatCheckpointReport(1, "cpu", "1.1", "2.8+cpu"));
        }));
        check(label.Text.Contains("carregado em CPU") && label.Text.Contains("PyTorch"),
            "Checkpoint verification shows package versions and CPU success");

        var pending = window.VerifyCheckpointAsync("local.ckpt", async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new BeatCheckpointReport(1, "cpu", "1.1", "2.8+cpu");
        });
        check(!verify.IsEnabled && cancel.IsEnabled, "Checkpoint verification shares the window cancellation state");
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        wait(pending);
        check(label.Text.Contains("cancelada") && verify.IsEnabled, "Canceling the checkpoint check frees the window");
    }

    private static void CheckRhythmEnvironment(GuitarTutorWindow window, Action<bool, string> check, Action<Task> wait)
    {
        var button = (Button)window.FindName("RhythmEnvironmentButton");
        var label = (TextBlock)window.FindName("RhythmEnvironmentText");
        var cancel = (Button)window.FindName("CancelButton");
        wait(window.CheckRhythmEnvironmentAsync(_ => Task.FromResult<MusicEnvironmentCheck.Result[]>(
            [new("FFmpeg", null), new("MSAF", "Dependência ausente.")])));
        check(button.IsEnabled && label.Text.Contains("FFmpeg — disponível")
            && label.Text.Contains("MSAF — Dependência ausente."),
            "The rhythm tab reports each environment check independently");

        var pending = window.CheckRhythmEnvironmentAsync(async token =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return [];
        });
        check(!button.IsEnabled && cancel.IsEnabled, "Environment verification shares the cancellation control");
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        wait(pending);
        check(button.IsEnabled && label.Text.Contains("cancelada"), "Canceling verification restores the environment button");
    }

    private static void CheckKnowledgeAndAiLab(GuitarTutorWindow window, MusicAnalysisResult piano,
        Action<bool, string> check, Action<Task> wait)
    {
        var profileCombo = (ComboBox)window.FindName("AiProfileCombo");
        var resetButton = (Button)window.FindName("ResetAiParametersButton");
        var catalogGrid = (DataGrid)window.FindName("AiCatalogGrid");
        check(profileCombo.Items.Count >= 4 && catalogGrid.Items.Count >= 30,
            "AI Lab loads built-in parameter profiles and full parameter catalog");

        window.AiParameters.BpOnsetThreshold = "0.42";
        resetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(window.AiParameters.BpOnsetThreshold == "0.65",
            "Reset AI parameters restores Basic Pitch default threshold");

        var tempDir = Directory.CreateTempSubdirectory("panda-ui-kb-");
        try
        {
            var store = new MusicKnowledgeStore(Path.Combine(tempDir.FullName, "kb"));
            window.UseKnowledgeStoreForTesting(store);

            var wav = Path.Combine(tempDir.FullName, "estudo.wav");
            File.WriteAllBytes(wav, [1, 3, 5, 7, 9]);

            var withHarmony = piano with
            {
                Chords = new ChordsComparisonResult(new Dictionary<string, ChordEngineResult>
                {
                    ["chordino"] = new("chordino", 40, [new("C:maj", 0, 1.0), new("G:7", 1.0, 2.0)])
                }),
                Transcription = null
            };
            var h = MusicSessionSummarizer.BuildPayload(withHarmony, "piano").Harmony;
            var task1 = store.RecordRunAndReindexAsync(wav, AnalysisRunKind.Chords, MusicAiParameterProfile.Default, withHarmony, h, null, null, null, null);
            wait(task1);
            var songId = task1.Result.Song.SongId;

            var extraPiano = piano with
            {
                Transcription = piano.Transcription! with
                {
                    Notes = [.. piano.Transcription.Notes, new(0.6, 1.1, 67, "G4", 0.8)]
                }
            };
            var task2 = store.RecordRunAndReindexAsync(wav, AnalysisRunKind.Piano, MusicAiParameterProfile.BuiltInProfiles[2], extraPiano, null, null, null, null, null);
            wait(task2);

            wait(window.SelectKnownAudioAsync(wav));
            var indexButton = (Button)window.FindName("IndexSongVectorsButton");
            check(indexButton.IsEnabled, "Opening an indexed recording restores the active song");

            var otherWav = Path.Combine(tempDir.FullName, "outro.wav");
            File.WriteAllBytes(otherWav, [2, 4, 6, 8]);
            var otherSong = store.RecordRunAndReindexAsync(otherWav, AnalysisRunKind.Chords,
                MusicAiParameterProfile.Default, withHarmony, h, null, null, null, null);
            wait(otherSong);
            var sources = (ListBox)window.FindName("RagSourcesList");
            var jump = (Button)window.FindName("JumpToRagSourceButton");
            var foreignChunk = store.LoadChunks(otherSong.Result.Song.SongId)[0];
            var localChunk = store.LoadChunks(songId)[0];
            sources.ItemsSource = new RagSearchHit[] { new(1, foreignChunk, 1, 0, 1, false), new(2, localChunk, 1, 0, 1, false) };
            sources.SelectedIndex = 0;
            check(!jump.IsEnabled, "A catalog source from another song cannot seek in the open audio");
            sources.SelectedIndex = 1;
            check(jump.IsEnabled, "A catalog source from the current song can set the excerpt start");

            var merged = window.MergeSelectedRuns();
            check(merged is not null && merged.Session.Harmony?.Chords.Count == 2
                && merged.Music.Transcription?.Notes.SequenceEqual(extraPiano.Transcription!.Notes) == true,
                "AI Lab merges harmony and piano transcription from separate runs");

            var modal = new MusicKnowledgeBaseWindow(store, songId);
            try
            {
                var songsList = (ListBox)modal.FindName("SongsListBox");
                var chunksGrid = (DataGrid)modal.FindName("ChunksGrid");
                var kindFilter = (ComboBox)modal.FindName("ChunkKindFilterBox");
                var noteBox = (TextBox)modal.FindName("NewSongNoteBox");
                var addNote = (Button)modal.FindName("AddSongNoteButton");
                var queryBox = (TextBox)modal.FindName("TestQueryBox");
                var simGrid = (DataGrid)modal.FindName("SimulationHitsGrid");
                var ctxBox = (TextBox)modal.FindName("SimulatedContextBox");

                check(songsList.Items.Count == 2 && chunksGrid.Items.Count >= 3,
                    "Knowledge Base modal displays indexed song and generated chunks");

                noteBox.Text = "Atenção ao G7 no segundo tempo.";
                addNote.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                kindFilter.SelectedIndex = 5; // UserAnnotation
                check(chunksGrid.Items.Count == 1,
                    "Adding a manual note reindexes and appears under UserAnnotation filter");
                kindFilter.SelectedIndex = 0;

                queryBox.Text = "Onde entra o acorde G7?";
                wait(modal.RunSimulationAsync(useVectorLookup: false));
                check(simGrid.Items.Count > 0 && ctxBox.Text.Contains("G7"),
                    "Knowledge Base modal RAG simulator retrieves relevant chunks and context");
            }
            finally
            {
                modal.Close();
            }
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }

    private static void CheckTheme(Action<bool, string> check)
    {
        var assembly = typeof(GuitarTutorWindow).Assembly.GetName().Name;
        var resources = new ResourceDictionary
        {
            Source = new Uri($"/{assembly};component/Resources/NativeTheme.xaml", UriKind.Relative)
        };
        var button = new Button { Content = "Teste", Style = (Style)resources[typeof(Button)] };
        button.ApplyTemplate();
        var buttonSurface = (Border)button.Template.FindName("Surface", button);
        check(((SolidColorBrush)buttonSurface.Background).Color == Color.FromRgb(0x25, 0x43, 0x68)
            && ((SolidColorBrush)button.Foreground).Color == Colors.White,
            "The global button template draws a dark background for the light caption");

        var tabControl = new TabControl { Style = (Style)resources[typeof(TabControl)] };
        var tab = new TabItem { Header = "Teste", IsSelected = true, Style = (Style)resources[typeof(TabItem)] };
        tabControl.Items.Add(tab);
        check(tabControl.Foreground is SolidColorBrush { Color: var panelColor } && panelColor == Colors.White
            && tab.Foreground is SolidColorBrush { Color: var tabColor } && tabColor == Colors.White,
            "Dark tab content has a white default foreground");
        tab.ApplyTemplate();
        var tabSurface = (Border)tab.Template.FindName("HeaderSurface", tab);
        var tabLabel = (ContentPresenter)tab.Template.FindName("HeaderLabel", tab);
        check(((SolidColorBrush)tabSurface.Background).Color == Colors.White
            && ((SolidColorBrush)tabLabel.GetValue(TextElement.ForegroundProperty)).Color == Colors.Black,
            "Selected tab headers show black text on a white background");
    }

    private static void CheckMusicStudioWorkspace(Action<bool, string> check, Action<Task> wait)
    {
        var workspace = new MusicStudioWorkspace();
        try
        {
            check(workspace.Host.IsDetachedStudioHost,
                "MusicStudioWorkspace creates a detached GuitarTutorWindow host");

            var detachedByModule = new Dictionary<MusicStudioModule, FrameworkElement>();
            foreach (var descriptor in MusicStudioModules.All)
            {
                var content = workspace.Host.DetachModuleContent(descriptor.Module);
                detachedByModule[descriptor.Module] = content;
            }

            check(detachedByModule.Count == 10,
                "MusicStudioWorkspace detaches all 10 studio module panels");

            var rhythmContent = detachedByModule[MusicStudioModule.Rhythm];
            var rhythmScope = NameScope.GetNameScope(rhythmContent);
            var stemsContent = detachedByModule[MusicStudioModule.Stems];
            var stemsScope = NameScope.GetNameScope(stemsContent);

            check(rhythmScope?.FindName("BeatPreviewStart") is Slider
                && stemsScope?.FindName("GuitarStereoModeBox") is ComboBox,
                "Detached module panels preserve local NameScope for ElementName bindings");

            workspace.Host.SelectAudio("studio-sample.wav");
            var sampleAnalysis = new MusicAnalysisResult(
                "1.0", 44100, 1, null, null, [],
                new TranscriptionResult("basic_pitch", 100, [new(0, 0.4, 64, "E4", 0.9)]));
            workspace.Host.SetAnalysis(sampleAnalysis, MusicSessionSummarizer.BuildPayload(sampleAnalysis));

            var transcriptionScope = NameScope.GetNameScope(detachedByModule[MusicStudioModule.Transcription]);
            var grid = transcriptionScope?.FindName("TranscriptionGrid") as DataGrid;
            check(workspace.Host.StudioActiveAudioName == "studio-sample.wav"
                && grid?.Items.Count == 1
                && grid.Items[0] is TranscriptionNoteEdit { Note: "E4" },
                "Detached studio host keeps audio state and transcription grid synchronized");
        }
        finally
        {
            wait(workspace.ShutdownAsync());
        }
    }
}
