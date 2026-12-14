using System.Text;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Coordination;
using MaestriniDev.Services.MusicTutor.Knowledge;
using MaestriniDev.Services.MusicTutor.Rhythm;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private MusicKnowledgeStore _knowledgeStore = new();
    private readonly MusicCatalogStatusCache _catalogStatus = new();
    private string? _currentSongId;

    internal MusicKnowledgeStore KnowledgeStore => _knowledgeStore;

    internal void UseKnowledgeStoreForTesting(MusicKnowledgeStore store)
    {
        _knowledgeStore = store;
        _currentSongId = null;
        _catalogStatus.RefreshCatalog(_knowledgeStore);
        RefreshCurrentSongRuns(null);
        UpdateKnowledgeButtons();
    }

    private void InitializeKnowledgeBase()
    {
        if (RagChatModelBox is not null && string.IsNullOrWhiteSpace(RagChatModelBox.Text))
            RagChatModelBox.Text = "qwen3:4b";
        if (RagEmbedModelBox is not null && string.IsNullOrWhiteSpace(RagEmbedModelBox.Text))
            RagEmbedModelBox.Text = "nomic-embed-text";
        _catalogStatus.RefreshCatalog(_knowledgeStore);
        UpdateKnowledgeButtons();
    }

    private async Task<string> RecordAudioRunInKnowledgeAsync(
        string audioPath,
        AnalysisRunKind kind,
        MusicAiParameterProfile profile,
        MusicAnalysisResult? analysis,
        HarmonicSummary? harmony,
        RhythmAnalysis? rhythm,
        StructureEstimate? structure,
        double? integratedLufs,
        double? samplePeakDbfs,
        CancellationToken token)
    {
        var revision = _rhythmAudioRevision;
        try
        {
            var (song, _) = await _knowledgeStore.RecordRunAndReindexAsync(
                audioPath, kind, profile, analysis, harmony, rhythm, structure, integratedLufs, samplePeakDbfs, token)
                .ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(revision, _rhythmAudioRevision))
                    ShowKnowledgeSong(song);
            });
            return "";
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var message = $"Falha ao atualizar a base RAG: {error.Message}";
            await Dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(revision, _rhythmAudioRevision))
                    RagSongStatusText.Text = message;
            });
            return " " + message;
        }
    }

    private void ShowKnowledgeSong(KnowledgeSongEntry? song)
    {
        RefreshCurrentSongRuns(song?.SongId);
        UpdateCurrentSongRagBanner(song);
    }

    internal async Task SelectKnownAudioAsync(string path)
    {
        if (!IsIdle || _closeRequested) return;
        SelectAudio(path);
        if (_knowledgeStore.LoadCatalog().Count == 0)
            return;

        var revision = _rhythmAudioRevision;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        KnowledgeSongEntry? song = null;
        string? failure = null;
        try
        {
            var songId = await _knowledgeStore.ResolveSongIdAsync(path, cancellation.Token).ConfigureAwait(false);
            song = _knowledgeStore.LoadSong(songId);
        }
        catch (Exception error)
        {
            failure = error.Message;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (!ReferenceEquals(revision, _rhythmAudioRevision)) return;
                if (cancellation.IsCancellationRequested)
                    StatusText.Text = "Consulta ao catálogo cancelada.";
                else if (failure is not null)
                    RagSongStatusText.Text = $"Falha ao consultar a base RAG: {failure}";
                else
                    ShowKnowledgeSong(song);
            }
            finally
            {
                _operation = null;
                UpdateButtons();
                FinishDeferredClose();
            }
        });
    }

    private void UpdateCurrentSongRagBanner(KnowledgeSongEntry? song)
    {
        if (song is not null)
            _catalogStatus.MarkCatalogHasSongs(true);
        if (RagSongStatusText is null)
            return;

        RagSongStatusText.Text = song is null
            ? "Base RAG: abra/analise um áudio ou consulte todo o catálogo."
            : $"Música na base: {song.Title} · {song.RunCount} run(s) · {song.ChunkCount} chunk(s) · {song.EmbeddedChunkCount} vetorizado(s)";
    }

    private void UpdateKnowledgeButtons()
    {
        var idle = IsIdle;
        if (AskRagButton is not null)
            AskRagButton.IsEnabled = idle && _catalogStatus.HasCatalogSongs;
        if (IndexSongVectorsButton is not null)
            IndexSongVectorsButton.IsEnabled = idle && _currentSongId is not null;
        if (RefreshOllamaModelsButton is not null)
            RefreshOllamaModelsButton.IsEnabled = idle;
        if (OpenKnowledgeBaseButton is not null)
            OpenKnowledgeBaseButton.IsEnabled = idle;
        if (JumpToRagSourceButton is not null)
            JumpToRagSourceButton.IsEnabled = idle && RagSourcesList?.SelectedItem is RagSearchHit hit
                && CanJumpToRagSource(hit);
    }

    private void OpenKnowledgeBase_Click(object sender, RoutedEventArgs e)
    {
        var modal = new MusicKnowledgeBaseWindow(_knowledgeStore, _currentSongId, RagEmbedModelBox?.Text)
        {
            Owner = this
        };
        modal.ShowDialog();
        _catalogStatus.RefreshCatalog(_knowledgeStore);
        if (_currentSongId is not null && _knowledgeStore.LoadSong(_currentSongId) is null)
            _currentSongId = null;
        RefreshCurrentSongRuns(_currentSongId);
        UpdateCurrentSongRagBanner(_currentSongId is null ? null : _knowledgeStore.LoadSong(_currentSongId));
        UpdateKnowledgeButtons();
    }

    private async void RefreshOllamaModels_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle) return;
        using var pipeline = InferenceRun.BeginPipeline();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = "Consultando modelos instalados no Ollama local…";

        try
        {
            var models = await MusicEmbeddingClient.ListInstalledModelsAsync(cancellation.Token);
            if (models.ChatModels.Length > 0)
            {
                RagChatModelBox.ItemsSource = models.ChatModels;
                if (!models.ChatModels.Contains(RagChatModelBox.Text))
                    RagChatModelBox.Text = models.ChatModels[0];
            }
            if (models.EmbeddingModels.Length > 0)
            {
                var currentEmbed = RagEmbedModelBox.Text;
                RagEmbedModelBox.ItemsSource = models.EmbeddingModels;
                if (string.IsNullOrWhiteSpace(currentEmbed) || !models.EmbeddingModels.Contains(currentEmbed))
                    RagEmbedModelBox.Text = models.EmbeddingModels[0];
                StatusText.Text = $"Modelos carregados ({models.ChatModels.Length} chat, {models.EmbeddingModels.Length} embedding).";
            }
            else
            {
                StatusText.Text = "Nenhum modelo de embedding encontrado no Ollama (ex.: rode 'ollama pull nomic-embed-text'). Busca léxica BM25 continua ativa.";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao listar modelos Ollama: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void IndexSongVectors_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || _currentSongId is not { } songId)
            return;

        var embedModel = RagEmbedModelBox.Text.Trim();
        using var pipeline = InferenceRun.BeginPipeline();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        UpdateButtons();
        StatusText.Text = $"Gerando vetores de embedding ({embedModel}) para a música atual…";

        try
        {
            var updated = await MusicEmbeddingClient.IndexSongEmbeddingsAsync(_knowledgeStore, songId, embedModel, token: cancellation.Token);
            UpdateCurrentSongRagBanner(updated);
            StatusText.Text = $"Embeddings indexados: {updated.EmbeddedChunkCount} chunks ({updated.EmbeddingDimensions} dims).";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha ao indexar vetores: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private async void AskRag_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle) return;
        var question = RagQuestionBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(question))
        {
            StatusText.Text = "Digite uma pergunta para consultar a base RAG.";
            return;
        }

        using var pipeline = InferenceRun.BeginPipeline();
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        StopSpeaking();
        _lastFeedback = null;
        TutorFeedbackBox.Clear();
        RagSourcesList.ItemsSource = null;
        UpdateButtons();
        StatusText.Text = "Buscando trechos musicais na base e consultando o Ollama…";

        try
        {
            var singleSong = RagIsolateSongBox.IsChecked == true;
            if (singleSong && _currentSongId is null)
            {
                StatusText.Text = "Abra uma música indexada ou desmarque o isolamento para consultar o catálogo.";
                return;
            }
            var embedModel = RagEmbedModelBox.Text.Trim();
            float[]? qVec = null;

            bool HasCompatibleVectors(KnowledgeSongEntry song) => song.EmbeddedChunkCount > 0
                && MusicEmbeddingClient.SameEmbeddingModel(song.EmbeddingModel, embedModel);
            var canUseVectors = singleSong
                ? _knowledgeStore.LoadSong(_currentSongId!) is { } song && HasCompatibleVectors(song)
                : _knowledgeStore.LoadCatalog().Any(HasCompatibleVectors);

            if (canUseVectors && !string.IsNullOrWhiteSpace(embedModel))
            {
                try
                {
                    qVec = (await MusicEmbeddingClient.EmbedBatchAsync([question], embedModel, cancellation.Token)).FirstOrDefault();
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // Degrada graciosamente para BM25 puro se modelo de embedding estiver offline.
                }
            }

            cancellation.Token.ThrowIfCancellationRequested();
            var search = MusicRagRetriever.Search(_knowledgeStore, _currentSongId, question, qVec,
                topK: 6, searchAllSongs: !singleSong, embeddingModel: embedModel);
            RagSourcesList.ItemsSource = search.Hits;
            if (search.Hits.Length == 0)
            {
                StatusText.Text = "Nenhum trecho encontrado na base de conhecimento.";
                return;
            }

            var reply = await MusicRagChatService.AskAsync(question, search, RagChatModelBox.Text, cancellation.Token);
            _lastFeedback = new MusicTutorFeedback(reply.Answer, [], "", reply.PracticeSuggestion, reply.ShortPandaSpeech);

            var sb = new StringBuilder();
            sb.AppendLine("Resposta (RAG por Música):");
            sb.AppendLine(reply.Answer);
            sb.AppendLine();
            if (reply.Citations.Length > 0)
            {
                sb.AppendLine("Fontes / Trechos Citados:");
                foreach (var source in search.Hits.Where(hit => reply.Citations.Contains($"#{hit.Rank}")))
                    sb.AppendLine($"- #{source.Rank} · {source.Chunk.SongTitle} · {source.Chunk.MeasureSpanLabel} · {source.Chunk.TimeSpanLabel}");
                sb.AppendLine();
            }
            sb.AppendLine("Sugestão Prática:");
            sb.AppendLine(reply.PracticeSuggestion);
            sb.AppendLine();
            sb.AppendLine("Fala do Panda:");
            sb.AppendLine(reply.ShortPandaSpeech);
            TutorFeedbackBox.Text = sb.ToString().TrimEnd();
            StatusText.Text = $"Resposta RAG concluída ({search.Hits.Length} fontes · {(search.UsedVectors ? "Híbrido Vetorial + BM25" : "BM25 Léxico")}).";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "Consulta RAG cancelada.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Falha no RAG: {ex.Message}";
        }
        finally
        {
            _operation = null;
            UpdateButtons();
            FinishDeferredClose();
        }
    }

    private void RagSourcesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateKnowledgeButtons();

    private bool CanJumpToRagSource(RagSearchHit hit) =>
        _audioPath is not null && hit.Chunk.SongId == _currentSongId;

    private void JumpToRagSource_Click(object sender, RoutedEventArgs e)
    {
        if (RagSourcesList.SelectedItem is not RagSearchHit hit || !CanJumpToRagSource(hit))
            return;

        var startText = hit.Chunk.StartSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
        if (PdfStartBox is not null)
            PdfStartBox.Text = startText;
        if (BeatPreviewStart is not null && BeatPreviewStart.Maximum >= hit.Chunk.StartSeconds)
            BeatPreviewStart.Value = hit.Chunk.StartSeconds;
        StatusText.Text = $"Início do trecho selecionado em {startText} s ({hit.Chunk.MeasureSpanLabel}).";
    }
}

