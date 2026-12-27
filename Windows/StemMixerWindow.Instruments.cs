using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private void RecordInstrumentAnalysis(string trackId, JsonElement result)
    {
        if (!_instrumentHistory.TryGetValue(trackId, out var history)) _instrumentHistory[trackId] = history = [];
        history.Add(result.Clone()); _instrumentAnalyses[trackId] = result.Clone();
        var next = MusicEventReview.FromInstrument(trackId, result);
        if (_vocalsTrackIndex >= 0 && trackId == _rows[_vocalsTrackIndex].Track.Id && (_detectionSettings.VocalMonophonicNoOverlap || _detectionSettings.FitVocalNotesToLyrics))
        {
            MusicEventReview.ApplyVocalMelodyOptions(next, _karaokeDoc, _detectionSettings.VocalMonophonicNoOverlap,
                _detectionSettings.FitVocalNotesToLyrics, t => LyricToReview(trackId, t, next.TimeBase));
            SuggestVoiceLinks(next);
        }
        var successful = result.TryGetProperty("results", out var data) ? data.EnumerateObject().Where(p => p.Value.TryGetProperty("status", out var status) && status.GetString() == "completed")
            .Select(p => p.Name == "notes" ? "note" : p.Name == "chords" ? "chord" : "beat").ToHashSet() : [];
        TrackEventReview Merge(TrackEventReview current, bool preserveExisting)
        {
            if (current.Events.Count > 0 && current.TimeBase != next.TimeBase) return current.Clone();
            // Preserve corrected/pending kinds while allowing previously missing rhythm/chords to populate.
            var protectedKinds = preserveExisting ? current.Events.Select(e => e.Kind).ToHashSet() : [];
            var merged = current.Clone();
            merged.Events = current.Events.Where(e => !successful.Contains(e.Kind) || protectedKinds.Contains(e.Kind)).Select(e => e.Clone())
                .Concat(next.Events.Where(e => !protectedKinds.Contains(e.Kind))).OrderBy(e => e.Start).ThenBy(e => e.End).Select(e => e.Clone()).ToList();
            if (!preserveExisting) { merged.AnalysisId = next.AnalysisId; merged.Stale = false; }
            merged.UpdatedAt = DateTimeOffset.UtcNow;
            return merged;
        }
        _eventReview.Tracks.TryGetValue(trackId, out var current);
        _eventReview.Tracks[trackId] = current is null ? next : Merge(current, current.Edited);
        if (_eventReview.Drafts.TryGetValue(trackId, out var draft))
        {
            var liveDraft = _eventEditors.TryGetValue(trackId, out var editor) ? editor.GetDraft() : draft;
            var mergedDraft = Merge(liveDraft, true);
            _eventReview.Drafts[trackId] = mergedDraft;
            editor?.MergeIncomingAnalysis(mergedDraft);
        }
        UpdateDetectedLeadSheetTiming(); RefreshEventOverlays(); MarkPackageChanged(); _ = RefreshLeadSheetPreviewsAsync();
    }
    private async Task<JsonElement> AnalyzeInstrumentAsync(int index, bool notes, bool rhythm, bool chords, CancellationToken token)
    {
        if (!notes && !rhythm && !chords) throw new InvalidOperationException("Selecione pelo menos uma análise.");
        var track = _rows[index].Track; var settings = _detectionSettings;
        var results = new Dictionary<string, JsonElement>();
        async Task Stage(string name, Func<Task<object>> analyze)
        {
            try { results[name] = JsonSerializer.SerializeToElement(new { status = "completed", result = await analyze() }); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { results[name] = JsonSerializer.SerializeToElement(new { status = "failed", error = error.Message }); }
        }
        var hash = await StageArtifactStore.HashFileAsync(track.Path, token);
        if (notes) await Stage("notes", async () =>
        {
            if (settings.InstrumentNoteEngine == "piano_transcription")
                await WslMusicAnalysisService.EnsurePianoAvailableAsync(token);
            return await WslMusicAnalysisService.AnalyzeWavAsync(track.Path, settings.InstrumentNoteOptions, token);
        });
        if (chords) await Stage("chords", async () => await WslMusicAnalysisService.AnalyzeWavAsync(track.Path, settings.ChordOptions, token));
        if (rhythm) await Stage("rhythm", async () =>
        {
            var checkpoint = ResolveRhythmCheckpoint();
            if (!BeatCheckpointSettings.IsAvailable(checkpoint)) throw new InvalidOperationException("Checkpoint de ritmo indisponível.");
            var source = settings.RhythmSource == "hpss" ? BeatSource.Hpss : BeatSource.Direct;
            var data = BeatTrackingResult.Parse(await new BeatThisWorker().TrackAsync(track.Path, checkpoint!, source, new BeatThisParameters(settings.RhythmDbn), token), source);
            var intervals = data.Beats.Zip(data.Beats.Skip(1), (a, b) => b - a).Where(d => d > 0).Order().ToArray();
            return new { engine = "beat-this", data.Source, data.DurationSeconds, data.Beats, data.Downbeats,
                bpm = intervals.Length == 0 ? (double?)null : Math.Round(60 / intervals[intervals.Length / 2], 2) };
        });
        token.ThrowIfCancellationRequested();
        if (!string.Equals(hash, await StageArtifactStore.HashFileAsync(track.Path, token), StringComparison.Ordinal))
            throw new IOException("O áudio foi alterado durante a análise. Execute novamente.");
        var completed = results.Values.Count(r => r.GetProperty("status").GetString() == "completed");
        return JsonSerializer.SerializeToElement(new { schemaVersion = 2, analysisId = Guid.NewGuid(), trackId = track.Id,
            instrument = track.Name, sourceSha256 = hash, timeBase = "source", timeUnit = "seconds", parameters = settings,
            createdAt = DateTimeOffset.UtcNow, status = completed == results.Count ? "completed" : completed == 0 ? "failed" : "partial", results });
    }
    private Dictionary<string, JsonElement> _instrumentAnalyses = [];
    private void AnalyzeInstrument_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TrackRow row }) return;
        var key = row.Track.Id;
        var modal = new Window { Title = "Análise · " + row.Track.Name, Owner = DialogOwner, Width = 850, Height = 650, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        modal.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        var panel = new DockPanel { Margin = new Thickness(12) }; modal.Content = panel;
        var actions = new WrapPanel(); DockPanel.SetDock(actions, Dock.Top); panel.Children.Add(actions);
        var notes = new CheckBox { Content = "Notas", IsChecked = true, Margin = new Thickness(8) };
        var rhythm = new CheckBox { Content = "Ritmo", IsChecked = true, Margin = new Thickness(8) };
        var chords = new CheckBox { Content = "Acordes", IsChecked = true, Margin = new Thickness(8) };
        actions.Children.Add(notes); actions.Children.Add(rhythm); actions.Children.Add(chords);
        var run = new Button { Content = "Analisar" }; actions.Children.Add(run);
        var cancel = new Button { Content = "Cancelar", IsEnabled = false }; actions.Children.Add(cancel);
        var copy = new Button { Content = "Copiar JSON" }; actions.Children.Add(copy);
        var json = new TextBox { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        var formatting = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        panel.Children.Add(json);
        var historyBox = new ComboBox { Width = 200, ItemsSource = _instrumentHistory.GetValueOrDefault(key)?.Select((r, i) => $"Execução {i + 1}").ToArray() };
        actions.Children.Add(historyBox);
        historyBox.SelectionChanged += (_, _) => { if (historyBox.SelectedIndex >= 0) json.Text = JsonSerializer.Serialize(_instrumentHistory[key][historyBox.SelectedIndex], formatting); };

        if (_instrumentAnalyses.TryGetValue(key, out var previous)) json.Text = JsonSerializer.Serialize(previous, formatting);
        var activate = new Button { Content = "Usar execução selecionada" }; actions.Children.Add(activate);
        activate.Click += (_, _) =>
        {
            if (historyBox.SelectedIndex < 0) return;
            _instrumentAnalyses[key] = _instrumentHistory[key][historyBox.SelectedIndex];
            if (!_eventReview.Tracks.TryGetValue(key, out var current) || !current.Edited)
                _eventReview.Tracks[key] = MusicEventReview.FromInstrument(key, _instrumentAnalyses[key]);
            RefreshEventOverlays(); MarkPackageChanged();
        };
        CancellationTokenSource? work = null;
        copy.Click += (_, _) => { if (json.Text.Length > 0) Clipboard.SetText(json.Text); };
        cancel.Click += (_, _) => work?.Cancel();
        modal.Closing += (_, args) => { if (work is not null) { args.Cancel = true; work.Cancel(); } };
        run.Click += async (_, _) =>
        {
            if (work is not null) return;
            using var cancellation = new CancellationTokenSource(); work = cancellation; run.IsEnabled = false; cancel.IsEnabled = true;
            try
            {
                json.Text = "Analisando a fonte original do instrumento…";
                var result = await AnalyzeInstrumentAsync(row.Index, notes.IsChecked == true, rhythm.IsChecked == true, chords.IsChecked == true, cancellation.Token);
                RecordInstrumentAnalysis(key, result);
                historyBox.ItemsSource = _instrumentHistory[key].Select((r, i) => $"Execução {i + 1}").ToArray();
                json.Text = JsonSerializer.Serialize(result, formatting); MarkPackageChanged();
            }
            catch (OperationCanceledException) { json.Text = "Análise cancelada; resultado anterior preservado."; }
            catch (Exception error) { json.Text = $"Não foi possível analisar: {error.Message}. O histórico anterior foi preservado."; }
            finally { work = null; run.IsEnabled = true; cancel.IsEnabled = false; }
        };
        modal.ShowDialog();
    }
}
