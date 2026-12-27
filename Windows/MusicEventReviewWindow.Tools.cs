using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed partial class MusicEventReviewWindow
{
    private KaraokeLyricsDocument? _lyrics;
    internal event Action? ReloadWordsRequested;
    internal event Action? LeadSheetRequested;
    private ComboBox? _phrasesCombo;
    private readonly TextBox _splitCharacter = new() { Width = 45, ToolTip = "Para dividir uma palavra: número de caracteres da parte esquerda. Vazio usa a posição proporcional ao tempo." };
    private readonly TextBlock _transportText = new() { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _transportTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private Func<double, string, Task>? _playTransport;
    private Func<Task>? _pauseTransport;
    private Func<string, (double? Position, bool Playing)>? _readTransport;
    private double? _playhead;
    private Action<double, string>? _seekTransport;
    internal void ConfigureSeekTransport(Action<double, string> seek) => _seekTransport = seek;
    private readonly CheckBox _followPlay = new() { Content = "Seguir reprodução", IsChecked = true };
    private void AddEditingTools(WrapPanel actions)
    {
        var delete = new Button { Content = "Excluir selecionados" }; actions.Children.Add(delete); delete.Click += (_, _) => DeleteSelectedEvents();
        var select = new Button { Content = "Selecionar todos visíveis" }; actions.Children.Add(select); select.Click += (_, _) => { if (Commit()) _grid.SelectAll(); };
        var reviewed = new Button { Content = "Marcar seleção revisada" }; actions.Children.Add(reviewed); reviewed.Click += (_, _) => MarkReviewed(false);
        var reviewAll = new Button { Content = "Revisar todos visíveis", ToolTip = "Marca apenas os eventos exibidos pelos filtros atuais." }; actions.Children.Add(reviewAll); reviewAll.Content = "Revisar visíveis e aplicar"; reviewAll.Click += (_, _) => ReviewAllAndApply(false);
        var applyAll = new Button { Content = "Revisar TODOS e aplicar", ToolTip = "Aprova todos os tipos desta trilha, inclusive os ocultos pelos filtros, e aplica à mesa." }; actions.Children.Add(applyAll); applyAll.Click += (_, _) => ReviewAllAndApply(true);
        var reloadWords = new Button { Content = "Recarregar palavras da letra", ToolTip = "Atualiza as palavras se a letra mudou em outra janela. A etapa anterior fica no Desfazer." }; actions.Children.Add(reloadWords); reloadWords.Click += (_, _) => { try { ReloadWordsRequested?.Invoke(); } catch (FormatException error) { _status.Text = error.Message; } };
        var play = new Button { Content = "▶ Play da mesa" }; actions.Children.Add(play); play.Click += async (_, _) => await PlayReviewAsync();
        var pause = new Button { Content = "Pausar" }; actions.Children.Add(pause); pause.Click += async (_, _) => { if (_pauseTransport is not null) await _pauseTransport(); };
        var selected = new Button { Content = "Ouvir desde a seleção" }; actions.Children.Add(selected); selected.Click += async (_, _) => await PlayReviewAsync(true);
        actions.Children.Add(_followPlay); actions.Children.Add(_transportText);
        var sheet = new Button { Content = "Real Book / letra com acordes…" }; actions.Children.Add(sheet); sheet.Click += (_, _) => { try { if (Commit()) LeadSheetRequested?.Invoke(); } catch (FormatException error) { _status.Text = error.Message; } };
        var pdf = new Button { Content = "Exportar PDF…", ToolTip = "Relatório dos eventos visíveis, com referência da onda quando carregada e letra." }; actions.Children.Add(pdf); pdf.Click += (_, _) => ChooseReviewPdf();
        var octaveDown = new Button { Content = "−1 oitava", ToolTip = "Desce as notas selecionadas no gráfico ou na tabela (Alt+↓)." };
        var octaveUp = new Button { Content = "+1 oitava", ToolTip = "Sobe as notas selecionadas no gráfico ou na tabela (Alt+↑)." };
        actions.Children.Insert(2, octaveDown);
        actions.Children.Insert(3, octaveUp);
        octaveDown.Click += (_, _) => ShiftSelectedOctave(-1);
        octaveUp.Click += (_, _) => ShiftSelectedOctave(1);
        PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.FocusedElement is TextBox || !_graph.IsKeyboardFocusWithin && !_grid.IsKeyboardFocusWithin) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
            {
                e.Handled = true;
                ShiftSelectedOctave(key == Key.Up ? 1 : -1);
            }
            else if (key == Key.Delete) { e.Handled = true; DeleteSelectedEvents(); }
        };
        _graph.Seek += time => { _playhead = time; _graph.SetPosition(time); _seekTransport?.Invoke(time, Result.TimeBase); };
        _transportTimer.Tick += (_, _) => UpdateTransportPosition();
        Loaded += (_, _) => { if (_readTransport is not null) _transportTimer.Start(); };
        Closed += (_, _) => _transportTimer.Stop();
    }
    internal void ShiftSelectedOctave(int direction)
    {
        if (_busy || !Commit()) return;
        try
        {
            RecordHistory();
            var changed = MusicEventReview.TransposeOctave(_grid.SelectedItems.OfType<MusicReviewEvent>(), direction);
            if (changed == 0)
            {
                _status.Text = "Selecione uma ou mais notas para mudar a oitava.";
                return;
            }
            _graphDirty = true;
            _grid.Items.Refresh();
            Draw();
            RecordHistory();
            DraftChanged?.Invoke();
            _status.Text = $"{changed} nota(s) transposta(s) uma oitava {(direction > 0 ? "acima" : "abaixo")}. Confira e aplique a revisão.";
        }
        catch (FormatException error) { _status.Text = error.Message; }
    }

    internal void DeleteSelectedEvents()
    {
        if (_busy || !Commit()) return; RecordHistory();
        var selected = _grid.SelectedItems.OfType<MusicReviewEvent>().ToArray(); if (selected.Length == 0) return;
        foreach (var item in selected) _events.Remove(item); _grid.Items.Refresh(); _graphDirty = true; Draw(); RecordHistory(); DraftChanged?.Invoke();
        _status.Text = $"{selected.Length} evento(s) excluído(s) do rascunho. Use Desfazer para recuperar.";
    }
    internal void MarkReviewed(bool allVisible)
    {
        try
        {
            if (_busy || !Commit()) return; RecordHistory();
            var items = (allVisible ? _grid.Items.OfType<MusicReviewEvent>() : _grid.SelectedItems.OfType<MusicReviewEvent>()).ToArray();
            var isCurrentLyric = MusicEventReview.CreateLyricsRevisionMatcher(_lyrics);
            foreach (var item in items) { MusicEventReview.Validate(new TrackEventReview { Events = [item.Clone()] }); if (item.LyricsRevision is not null && !isCurrentLyric(item.LyricsRevision)) throw new FormatException("Refaça os vínculos desatualizados antes de aprovar."); }
            if (Result.Stale) foreach (var item in _events) item.Reviewed = false;
            Result.Stale = false;
            foreach (var item in items) item.Reviewed = true;
            _graphDirty = true; Draw();
            _grid.Items.Refresh(); RecordHistory(); DraftChanged?.Invoke(); _status.Text = $"{items.Length} evento(s) marcado(s) como revisado(s).";
        }
        catch (FormatException error) { _status.Text = error.Message; }
    }
    internal bool ReviewAllAndApply(bool includeHidden = true)
    {
        try
        {
            if (_busy || !Commit()) return false;
            PrepareReviewRequested?.Invoke(); RecordHistory();
            var items = (includeHidden ? _events : _grid.Items.OfType<MusicReviewEvent>()).ToArray();
            var revision = MusicEventReview.LyricsRevision(_lyrics);
            var isCurrentLyric = MusicEventReview.CreateLyricsRevisionMatcher(_lyrics, revision);
            var unresolved = 0;
            foreach (var item in items.Where(e => e.Kind == "note" && e.LyricsRevision is not null && !isCurrentLyric(e.LyricsRevision)))
            {
                if (_lyrics is not null && item.LineIndex is int line)
                {
                    try
                    {
                        var check = item.Clone(); MusicEventReview.Bind(check, _lyrics, line, item.WordIndex, item.LyricScope, item.CharacterStart ?? 0, item.CharacterLength ?? 1, revision);
                        if (check.LyricText == item.LyricText) { item.LyricsRevision = revision; item.WordText = check.WordText; item.PhraseText = check.PhraseText; }
                        else unresolved++;
                    }
                    catch (FormatException) { unresolved++; }
                }
                else unresolved++;
            }
            var current = items.Where(e => e.Kind != "word" || e.LyricsRevision is null || isCurrentLyric(e.LyricsRevision)).ToArray();
            foreach (var item in current) MusicEventReview.Validate(new TrackEventReview { Events = [item.Clone()] });
            if (Result.Stale) foreach (var item in _events) item.Reviewed = false;
            foreach (var item in current) item.Reviewed = true;
            Result.Stale = false; _graphDirty = true; _grid.Items.Refresh(); RecordHistory(); Draw(); DraftChanged?.Invoke();
            if (!ApplyReviewNow()) return false;
            _status.Text = $"{current.Length} evento(s) revisados e aplicados à mesa e à partitura." + (unresolved > 0 ? $" {unresolved} vínculo(s) antigos da letra foram preservados e não serão usados na letra da partitura até serem corrigidos." : "");
            return true;
        }
        catch (Exception error) when (error is FormatException or InvalidOperationException) { _status.Text = error.Message; return false; }
    }
    internal void ConfigureTransport(Func<double, string, Task> play, Func<Task> pause, Func<string, (double? Position, bool Playing)> position)
    { _playTransport = play; _pauseTransport = pause; _readTransport = position; if (IsLoaded) _transportTimer.Start(); }
    internal async Task PlayReviewAsync(bool selected = false)
    {
        try
        {
            if (_playTransport is null) { _status.Text = "Abra esta revisão pela mesa para ouvir o áudio."; return; }
            var state = _readTransport?.Invoke(Result.TimeBase);
            if (!selected && state?.Playing == true && _pauseTransport is not null) { await _pauseTransport(); return; }
            var time = selected ? (_grid.SelectedItem as MusicReviewEvent)?.Start ?? _playhead ?? 0 : _playhead ?? (_grid.SelectedItem as MusicReviewEvent)?.Start ?? 0;
            await _playTransport(time, Result.TimeBase); UpdateTransportPosition();
        }
        catch (Exception error) { _status.Text = error.Message; }
    }
    private void UpdateTransportPosition()
    {
        if (!IsVisible || ResizeDeferral.IsActive(this) || _readTransport is null) return;
        var (position, playing) = _readTransport(Result.TimeBase); _playhead = position; _graph.SetPosition(position);
        if (position is double time) { _transportText.Text = $"{TimeSpan.FromSeconds(time):mm\\:ss\\.fff} · {(playing ? "reproduzindo" : "pausado")}"; if (playing && _followPlay.IsChecked == true) _graph.FollowPosition(time); }
    }
    internal void ReplaceWords(TrackEventReview updated, KaraokeLyricsDocument? lyrics)
    {
        if (!Commit()) return; RecordHistory();
        var current = Snapshot(); current.Events.RemoveAll(e => e.Kind == "word"); current.Events.AddRange(updated.Events.Where(e => e.Kind == "word").Select(e => e.Clone()));
        current.WordsIncluded = updated.WordsIncluded; current.WordSourceIds = updated.WordSourceIds.ToList(); current.SourceLyricsRevision = updated.SourceLyricsRevision;
        Load(current); UpdateLyricsContext(lyrics); DraftChanged?.Invoke(); _status.Text = "Palavras atualizadas pela letra atual. As alterações anteriores estão no Desfazer.";
    }
    internal void UpdateSyllableContext(string previous,KaraokeLyricsDocument document)
    {
        var revision=MusicEventReview.LyricsRevision(document);
        void Migrate(TrackEventReview state){if(state.SourceLyricsRevision==previous)state.SourceLyricsRevision=revision;foreach(var item in state.Events)if(item.LyricsRevision==previous)item.LyricsRevision=revision;}
        foreach(var state in _undo.Concat(_redo).Append(_historyCurrent).Append(Result))Migrate(state);
        foreach(var item in _events)if(item.LyricsRevision==previous)item.LyricsRevision=revision;
        UpdateLyricsContext(document);_graphDirty=true;Draw();
    }
    internal void UpdateLyricsContext(KaraokeLyricsDocument? lyrics) { _lyrics = lyrics; if (_phrasesCombo is not null) _phrasesCombo.ItemsSource = lyrics?.Lines.Select(l => l.Text).ToArray(); }

    internal int ApplyMonophonicLyricFit(bool fitToLyrics = true)
    {
        if (_busy || !Commit()) return 0;
        RecordHistory();
        var current = Snapshot();
        var beforeNotes = current.Events.Count(e => e.Kind == "note");
        var hasLyrics = fitToLyrics && _lyrics is { Lines.Count: > 0 };
        var settings = (_getDetectionSettings?.Invoke() ?? new()) with { VocalMonophonicNoOverlap = true, FitVocalNotesToLyrics = hasLyrics };
        MusicEventReview.ApplyVocalMelodyOptions(current, _lyrics, settings, _fromLyricTime);
        Load(current);
        _graphDirty = true;
        Draw();
        RecordHistory();
        DraftChanged?.Invoke();
        var afterNotes = _events.Count(e => e.Kind == "note");
        var boundNotes = _events.Count(e => e.Kind == "note" && !string.IsNullOrWhiteSpace(e.LyricText));
        _status.Text = hasLyrics
            ? $"Melodia única aplicada: {beforeNotes} → {afterNotes} nota(s) sem sobreposição; {boundNotes} encaixada(s) na letra. " +
                $"{MusicEventReview.CountUnlinkedWords(_lyrics, _events, _fromLyricTime)} palavra(s) sem nota vinculada. Use Desfazer para reverter."
            : $"Melodia única aplicada: {beforeNotes} → {afterNotes} nota(s) sem sobreposição. Reconheça ou carregue a letra para encaixar cada nota automaticamente.";
        return afterNotes;
    }
}
