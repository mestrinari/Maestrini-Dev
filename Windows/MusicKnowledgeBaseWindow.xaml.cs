using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Knowledge;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class MusicKnowledgeBaseWindow : Window
{
    private readonly MusicKnowledgeStore _store;
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<KnowledgeSongEntry> _allSongs = [];
    private ChunkRow[] _currentChunkRows = [];
    private string? _initialSongId;
    private bool _isClosed;
    private bool _busy;

    internal sealed record ChunkRow(MusicKnowledgeChunk Chunk, bool HasVector)
    {
        public MusicChunkKind Kind => Chunk.Kind;
        public string MeasureSpanLabel => Chunk.MeasureSpanLabel;
        public string TimeSpanLabel => Chunk.TimeSpanLabel;
        public string? SectionLabel => Chunk.SectionLabel;
        public int TokenEstimate => Chunk.TokenEstimate;
        public string Header => Chunk.Header;
    }

    public MusicKnowledgeBaseWindow() : this(new MusicKnowledgeStore(), null)
    {
    }

    internal MusicKnowledgeBaseWindow(MusicKnowledgeStore store, string? selectedSongId = null, string? defaultEmbedModel = null)
    {
        _store = store;
        _initialSongId = selectedSongId;
        InitializeComponent();
        Closed += (_, _) =>
        {
            _isClosed = true;
            _lifetime.Cancel();
            if (!_busy)
                _lifetime.Dispose();
        };
        if (!string.IsNullOrWhiteSpace(defaultEmbedModel))
            ModalEmbedModelBox.Text = defaultEmbedModel;
        LoadCatalog(selectedSongId);
    }

    internal KnowledgeSongEntry? SelectedSong => SongsListBox.SelectedItem as KnowledgeSongEntry;

    internal void LoadCatalog(string? selectSongId = null)
    {
        _allSongs = _store.LoadCatalog();
        var totalRuns = _allSongs.Sum(s => s.RunCount);
        var totalChunks = _allSongs.Sum(s => s.ChunkCount);
        var totalVecs = _allSongs.Sum(s => s.EmbeddedChunkCount);
        var totalKb = _allSongs.Sum(s => s.DiskBytes) / 1024.0;
        SummaryBannerText.Text = string.Create(CultureInfo.InvariantCulture,
            $"{_allSongs.Count} música(s) · {totalRuns} execução(ões) · {totalChunks} chunk(s) · {totalVecs} vetorizado(s) · {totalKb:F1} KiB em disco");

        ApplySongFilter(selectSongId);
        UpdateActionButtons();
    }

    private void ApplySongFilter(string? preferredSongId = null)
    {
        var filter = (SongFilterBox.Text ?? "").Trim();
        var currentId = preferredSongId ?? SelectedSong?.SongId ?? _initialSongId;
        var filtered = string.IsNullOrEmpty(filter)
            ? _allSongs
            : _allSongs.Where(s =>
                s.Title.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || (s.EstimatedKey?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false)).ToArray();

        SongsListBox.ItemsSource = filtered;
        if (filtered.Count > 0)
            SongsListBox.SelectedItem = filtered.FirstOrDefault(s => s.SongId == currentId) ?? filtered[0];
        else
            RenderSelectedSong(null);
    }

    private void SongFilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplySongFilter();

    private void SongsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RenderSelectedSong(SelectedSong);
        UpdateActionButtons();
    }

    private void RenderSelectedSong(KnowledgeSongEntry? song)
    {
        if (song is null)
        {
            SelectedSongTitleText.Text = "Nenhuma música selecionada";
            SelectedSongMetaText.Text = "Analise uma música no Tutor ou importe um pacote .pandakb.zip.";
            LinkedHashesText.Text = "";
            RunsGrid.ItemsSource = null;
            RunParamsBox.Clear();
            _currentChunkRows = [];
            ChunksGrid.ItemsSource = null;
            SelectedChunkTextBox.Clear();
            return;
        }

        _initialSongId = song.SongId;
        SelectedSongTitleText.Text = $"{song.Title}  [{song.SongId}]";
        SelectedSongMetaText.Text = string.Create(CultureInfo.InvariantCulture,
            $"Arquivo: {song.PrimaryFileName} · Duração: {song.DurationSeconds:F2}s · Tom: {song.EstimatedKey ?? "—"} · " +
            $"Compasso: {song.PrimaryMeter ?? "—"} · BPM: {song.AverageBpm?.ToString("F1", CultureInfo.InvariantCulture) ?? "—"} · " +
            $"Vetores: {song.EmbeddedChunkCount}/{song.ChunkCount} ({song.EmbeddingModel ?? "nenhum"})");
        LinkedHashesText.Text = $"SHA-256 vinculados (faixa + stems): {string.Join(", ", song.LinkedAudioHashes.Select(h => h[..Math.Min(12, h.Length)]))}";

        var runs = _store.LoadRuns(song.SongId).OrderByDescending(r => r.CreatedAtUtc).ToArray();
        RunsGrid.ItemsSource = runs;
        if (runs.Length > 0)
            RunsGrid.SelectedIndex = 0;
        else
            RunParamsBox.Clear();

        var chunks = _store.LoadChunks(song.SongId);
        var vectors = _store.LoadEmbeddings(song.SongId)?.Vectors.Select(v => v.ChunkId).ToHashSet(StringComparer.Ordinal) ?? [];
        _currentChunkRows = chunks.Select(c => new ChunkRow(c, vectors.Contains(c.ChunkId))).ToArray();
        ApplyChunkFilter();
    }

    private void ApplyChunkFilter()
    {
        if (ChunksGrid is null || ChunkKindFilterBox is null || ChunkSearchBox is null)
            return;

        var kindTag = (ChunkKindFilterBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        var query = (ChunkSearchBox.Text ?? "").Trim();
        IEnumerable<ChunkRow> rows = _currentChunkRows;

        if (!string.IsNullOrEmpty(kindTag) && Enum.TryParse<MusicChunkKind>(kindTag, out var kind))
            rows = rows.Where(r => r.Kind == kind);
        if (!string.IsNullOrEmpty(query))
            rows = rows.Where(r => r.Chunk.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Chunk.Header.Contains(query, StringComparison.OrdinalIgnoreCase));

        var list = rows.ToArray();
        ChunksGrid.ItemsSource = list;
        if (list.Length > 0)
            ChunksGrid.SelectedIndex = 0;
        else
            SelectedChunkTextBox.Clear();
    }

    private void ChunkFilter_Changed(object sender, EventArgs e) => ApplyChunkFilter();

    private void RunsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RunsGrid.SelectedItem is AnalysisRunRecord run)
        {
            RunParamsBox.Text = $"Run: {run.RunId} ({run.Kind}) · Perfil: {run.ProfileName}\n" +
                                $"Métricas: {run.MetricsSummary}\n" +
                                JsonSerializer.Serialize(run.Profile, new JsonSerializerOptions { WriteIndented = true });
        }
        else
        {
            RunParamsBox.Clear();
        }
        UpdateActionButtons();
    }

    private void ChunksGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChunksGrid.SelectedItem is ChunkRow row)
        {
            SelectedChunkTextBox.Text =
                $"ID: {row.Chunk.ChunkId} | Tipo: {row.Kind} | Compassos: {row.MeasureSpanLabel} | Tempo: {row.TimeSpanLabel} | " +
                $"Tokens est.: {row.TokenEstimate} | Vetorizado: {(row.HasVector ? "Sim" : "Não")}\n" +
                $"Palavras-chave: {string.Join(", ", row.Chunk.Keywords)}\n" +
                new string('-', 60) + "\n" +
                row.Chunk.Text;
        }
        else
        {
            SelectedChunkTextBox.Clear();
        }
    }

    private void AddSongNote_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed || SelectedSong is not { } song)
            return;
        try
        {
            var updated = _store.AddUserNote(song.SongId, NewSongNoteBox.Text);
            NewSongNoteBox.Clear();
            LoadCatalog(updated.SongId);
            ModalStatusText.Text = "Anotação salva e chunks reindexados.";
        }
        catch (FormatException ex)
        {
            ModalStatusText.Text = ex.Message;
        }
    }

    private void DeleteSelectedRun_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed || SelectedSong is not { } song || RunsGrid.SelectedItem is not AnalysisRunRecord run)
            return;
        try
        {
            var updated = _store.DeleteRun(song.SongId, run.RunId);
            LoadCatalog(updated.SongId);
            ModalStatusText.Text = $"Execução {run.RunId} removida.";
        }
        catch (Exception ex)
        {
            ModalStatusText.Text = $"Falha ao remover execução: {ex.Message}";
        }
    }

    private void ReindexChunks_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed || SelectedSong is not { } song)
            return;
        try
        {
            var updated = _store.ReindexSong(song.SongId);
            LoadCatalog(updated.SongId);
            ModalStatusText.Text = $"{updated.ChunkCount} chunk(s) reconstruídos para '{updated.Title}'.";
        }
        catch (Exception ex)
        {
            ModalStatusText.Text = $"Falha ao reindexar chunks: {ex.Message}";
        }
    }

    private async void IndexEmbeddings_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed || SelectedSong is not { } song)
            return;
        var model = ModalEmbedModelBox.Text.Trim();
        _busy = true;
        UpdateActionButtons();
        ModalStatusText.Text = $"Gerando embeddings com '{model}' no Ollama local...";
        try
        {
            var updated = await MusicEmbeddingClient.IndexSongEmbeddingsAsync(
                _store, song.SongId, model, token: _lifetime.Token);
            if (_isClosed)
                return;
            LoadCatalog(updated.SongId);
            ModalStatusText.Text = $"{updated.EmbeddedChunkCount} vetores ({updated.EmbeddingDimensions} dims) indexados para '{updated.Title}'.";
        }
        catch (OperationCanceledException) when (_isClosed)
        {
        }
        catch (Exception ex)
        {
            if (!_isClosed)
                ModalStatusText.Text = $"Falha nos embeddings: {ex.Message}";
        }
        finally
        {
            _busy = false;
            if (_isClosed)
                _lifetime.Dispose();
            else
                UpdateActionButtons();
        }
    }

    private async void RunRagSimulation_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed)
            return;
        _busy = true;
        UpdateActionButtons();
        try
        {
            await RunSimulationAsync(useVectorLookup: true);
        }
        catch (Exception ex)
        {
            if (!_isClosed)
                ModalStatusText.Text = $"Falha na simulação RAG: {ex.Message}";
        }
        finally
        {
            _busy = false;
            if (_isClosed)
                _lifetime.Dispose();
            else
                UpdateActionButtons();
        }
    }

    internal Task RunSimulationAsync(bool useVectorLookup)
    {
        var query = TestQueryBox.Text;
        var singleSong = SimulateSingleSongBox.IsChecked == true;
        var songId = SelectedSong?.SongId;
        var topK = int.TryParse((SimulationTopKBox.SelectedItem as ComboBoxItem)?.Tag?.ToString(), out var k) ? k : 5;
        var embedModel = ModalEmbedModelBox.Text.Trim();

        return ExecuteSimulationAsync(query, singleSong, songId, topK, embedModel, useVectorLookup);
    }

    private async Task ExecuteSimulationAsync(string query, bool singleSong, string? songId, int topK, string embedModel, bool useVectorLookup)
    {
        if (singleSong && songId is null)
        {
            ModalStatusText.Text = "Selecione uma música para simular a consulta isolada.";
            return;
        }

        float[]? qVec = null;
        bool HasCompatibleVectors(KnowledgeSongEntry song) => song.EmbeddedChunkCount > 0
            && MusicEmbeddingClient.SameEmbeddingModel(song.EmbeddingModel, embedModel);
        if (useVectorLookup && !string.IsNullOrWhiteSpace(embedModel)
            && (singleSong ? SelectedSong is { } song && HasCompatibleVectors(song) : _allSongs.Any(HasCompatibleVectors)))
        {
            try
            {
                qVec = (await MusicEmbeddingClient.EmbedBatchAsync([query], embedModel, _lifetime.Token)).FirstOrDefault();
            }
            catch (OperationCanceledException) when (_isClosed)
            {
                return;
            }
            catch (Exception ex)
            {
                if (_isClosed) return;
                ModalStatusText.Text = $"Embedding da consulta indisponível ({ex.Message}); usando fallback léxico BM25.";
            }
        }

        if (_isClosed)
            return;

        var result = MusicRagRetriever.Search(_store, songId, query, qVec, topK,
            searchAllSongs: !singleSong, embeddingModel: embedModel);
        SimulationHitsGrid.ItemsSource = result.Hits;
        SimulatedContextBox.Text = result.FormattedContext;
        ModalStatusText.Text = $"Simulação concluída: {result.Hits.Length} chunk(s) recuperados ({(result.UsedVectors ? "Híbrido Vetorial + BM25" : "Léxico BM25")}).";
    }

    private void ExportPackage_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed || SelectedSong is not { } song)
            return;
        var dialog = new SaveFileDialog
        {
            Filter = "Pacote Base de Conhecimento Panda (*.pandakb.zip)|*.pandakb.zip",
            FileName = $"{song.Title}.pandakb.zip",
            DefaultExt = ".pandakb.zip",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            _store.ExportSongPackage(song.SongId, dialog.FileName);
            ModalStatusText.Text = $"Pacote exportado em {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex)
        {
            ModalStatusText.Text = $"Falha ao exportar pacote: {ex.Message}";
        }
    }

    private void ImportPackage_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed)
            return;
        var dialog = new OpenFileDialog
        {
            Filter = "Pacote Base de Conhecimento Panda (*.pandakb.zip)|*.pandakb.zip"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var imported = _store.ImportSongPackage(dialog.FileName);
            LoadCatalog(imported.SongId);
            ModalStatusText.Text = $"Música '{imported.Title}' importada com {imported.ChunkCount} chunk(s).";
        }
        catch (Exception ex)
        {
            ModalStatusText.Text = $"Falha ao importar pacote: {ex.Message}";
        }
    }

    private void DeleteSong_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _isClosed || SelectedSong is not { } song)
            return;
        try
        {
            _store.DeleteSong(song.SongId);
            LoadCatalog();
            ModalStatusText.Text = $"Música '{song.Title}' removida da base.";
        }
        catch (Exception ex)
        {
            ModalStatusText.Text = $"Falha ao excluir música: {ex.Message}";
        }
    }

    private void RefreshCatalog_Click(object sender, RoutedEventArgs e) => LoadCatalog(SelectedSong?.SongId);

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateActionButtons()
    {
        var canEdit = !_busy;
        var hasSong = SelectedSong is not null && canEdit;
        AddSongNoteButton.IsEnabled = hasSong;
        ReindexChunksButton.IsEnabled = hasSong;
        IndexEmbeddingsButton.IsEnabled = hasSong;
        ExportPackageButton.IsEnabled = hasSong;
        DeleteSongButton.IsEnabled = hasSong;
        DeleteSelectedRunButton.IsEnabled = hasSong && RunsGrid.SelectedItem is AnalysisRunRecord;
    }
}

