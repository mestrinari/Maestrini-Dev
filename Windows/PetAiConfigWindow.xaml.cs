using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor.Knowledge;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Services.PetAi.Knowledge;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class PetAiConfigWindow : Window
{
    private readonly ObservableCollection<TriggerFormatRule> _formatRules = new();
    private bool _loadingRule;
    private PetAiPipelineConfig _loadedConfig = null!;

    internal PetAiPipelineConfig? SavedConfig { get; private set; }

    public PetAiConfigWindow()
    {
        InitializeComponent();
        LoadConfig();
        _ = LoadOllamaModelsAsync();
    }

    private void LoadConfig()
    {
        var cfg = _loadedConfig = PetAiPipelineConfigStore.Load();
        PrimaryModelCombo.Text = cfg.PrimaryModel;
        KeepAliveCombo.Text = cfg.KeepAlive;

        EnabledCheck.IsChecked = cfg.Proofreader.Enabled;
        AutoRunCheck.IsChecked = cfg.Proofreader.AutoRunAfterTranscription;
        ProofreaderModelCombo.Text = cfg.Proofreader.Model;
        StyleCombo.SelectedIndex = cfg.Proofreader.Style == ProofreadStyle.Conservative ? 1 : 0;
        TemperatureBox.Text = cfg.Proofreader.Temperature.ToString("0.0#", CultureInfo.InvariantCulture);
        PromptBox.Text = cfg.Proofreader.CustomSystemPrompt;
        GlossaryBox.Text = string.Join(Environment.NewLine, cfg.Proofreader.GlossaryHints);

        _formatRules.Clear();
        foreach (var rule in cfg.FormatRules)
        {
            _formatRules.Add(new TriggerFormatRule
            {
                Name = rule.Name,
                TargetMode = rule.TargetMode,
                TriggerPhrase = rule.TriggerPhrase,
                OutputTemplate = rule.OutputTemplate
            });
        }
        FormatRulesList.ItemsSource = _formatRules;
        if (_formatRules.Count > 0)
            FormatRulesList.SelectedIndex = 0;

        EnableInlineRulesCheck.IsChecked = cfg.EnableInlineFormattingRules;
        InlineRulesBox.Text = VoiceFormattingRuleEngine.FormatRulesToLines(cfg.InlineFormatRules);

        FishApiKeyBox.Password = cfg.FishAudio.ApiKey;
        FishModelBox.Text = cfg.FishAudio.Model;
        FishReferenceIdBox.Text = cfg.FishAudio.ReferenceId;
        FishSaveDirectoryBox.Text = FishAudioTtsService.ResolveSaveDirectory(cfg.FishAudio);
        FishEnablePromptFormatCheck.IsChecked = cfg.FishAudio.EnablePromptFormatting;
        FishNormalizeLoudnessCheck.IsChecked = cfg.FishAudio.NormalizeLoudness;
        var intensityTag = cfg.FishAudio.ListIntensity.ToString();
        FishListIntensityCombo.SelectedItem = FishListIntensityCombo.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), intensityTag, StringComparison.OrdinalIgnoreCase))
            ?? FishListIntensityCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag?.ToString() == "Moderate");
        FishCustomListTagsBox.Text = cfg.FishAudio.CustomListTags;

        RefreshRagStats();
    }

    private void RefreshRagStats()
    {
        try
        {
            var db = PetKnowledgeStore.Load();
            var glossaryCount = db.Chunks.Count(c => c.Collection == PetKnowledgeCollections.Glossary);
            var templatesCount = db.Chunks.Count(c => c.Collection == PetKnowledgeCollections.Templates);
            var docsCount = db.Chunks.Count(c => c.Collection == PetKnowledgeCollections.WorkspaceDocs);
            RagStatsText.Text = $"Chunks indexados — Glossário: {glossaryCount} | Templates: {templatesCount} | Documentos: {docsCount}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            RagStatsText.Text = error.Message;
        }
    }

    private void ImportRagDoc_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importar documento para o RAG do Pet AI",
            Filter = "Documentos e notas|*.md;*.txt;*.manote;*.json|Todos os arquivos (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        ApplyRagUpdate(() =>
        {
            var db = PetKnowledgeStore.Load();
            var added = 0;
            foreach (var path in dialog.FileNames)
            {
                var text = File.ReadAllText(path);
                var name = Path.GetFileName(path);
                var chunks = PetKnowledgeChunker.ChunkDocument(text, name, PetKnowledgeCollections.WorkspaceDocs);
                PetKnowledgeStore.UpsertSourceChunks(db, PetKnowledgeCollections.WorkspaceDocs, name, chunks);
                added += chunks.Count;
            }
            PetKnowledgeStore.Save(db);
            return $"{added} chunk(s) importado(s) para o RAG.";
        });
    }

    private void SyncGlossaryRag_Click(object sender, RoutedEventArgs e)
    {
        ApplyRagUpdate(() =>
        {
            var lines = GlossaryBox.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            var chunks = PetKnowledgeChunker.ChunkGlossaryLines(lines);
            var db = PetKnowledgeStore.Load();
            PetKnowledgeStore.UpsertSourceChunks(db, PetKnowledgeCollections.Glossary, "Glossário", chunks);
            PetKnowledgeStore.Save(db);
            return $"{chunks.Count} termo(s) sincronizado(s) no RAG.";
        });
    }

    private void ClearRag_Click(object sender, RoutedEventArgs e)
    {
        ApplyRagUpdate(() =>
        {
            PetKnowledgeStore.Save(new PetKnowledgeDatabase());
            return "Base RAG limpa.";
        });
    }

    private void ApplyRagUpdate(Func<string> update)
    {
        try { FeedbackText.Text = update(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            FeedbackText.Text = "A atualização do RAG falhou. " + error.Message;
        }
        RefreshRagStats();
    }

    private async System.Threading.Tasks.Task LoadOllamaModelsAsync()
    {
        try
        {
            var models = await MusicEmbeddingClient.ListInstalledModelsAsync();
            foreach (var model in models.ChatModels)
            {
                PrimaryModelCombo.Items.Add(model);
                ProofreaderModelCombo.Items.Add(model);
            }
            ModelsStatusText.Text = $"{models.ChatModels.Length} modelo(s) de chat disponível(is).";
        }
        catch
        {
            ModelsStatusText.Text = "Ollama offline (pode digitar o nome do modelo).";
        }
    }

    private void ResetPrompt_Click(object sender, RoutedEventArgs e)
    {
        PromptBox.Text = string.Empty;
        FeedbackText.Text = "Prompt customizado limpo (usará o padrão do estilo selecionado).";
    }

    private void ResetInlineRules_Click(object sender, RoutedEventArgs e)
    {
        InlineRulesBox.Text = VoiceFormattingRuleEngine.FormatRulesToLines(PetAiPipelineConfig.CreateDefaultInlineRules());
        FeedbackText.Text = "Exemplos padrão de gatilhos restaurados.";
    }

    private void FormatRulesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _loadingRule = true;
        try
        {
            if (FormatRulesList.SelectedItem is not TriggerFormatRule rule)
            {
                RuleNameBox.Text = string.Empty;
                TriggerPhraseBox.Text = string.Empty;
                OutputTemplateBox.Text = string.Empty;
                RuleModeCombo.SelectedIndex = 0;
                return;
            }

            RuleNameBox.Text = rule.Name;
            TriggerPhraseBox.Text = rule.TriggerPhrase;
            OutputTemplateBox.Text = rule.OutputTemplate;
            RuleModeCombo.SelectedIndex = rule.TargetMode switch
            {
                "Task" => 1,
                "FreeText" => 2,
                _ => 0
            };
        }
        finally
        {
            _loadingRule = false;
        }
    }

    private void FormatRuleField_Changed(object sender, TextChangedEventArgs e) => SyncSelectedFormatRule();

    private void FormatRuleMode_Changed(object sender, SelectionChangedEventArgs e) => SyncSelectedFormatRule();

    private void SyncSelectedFormatRule()
    {
        if (_loadingRule || FormatRulesList.SelectedItem is not TriggerFormatRule rule)
            return;

        rule.Name = RuleNameBox.Text?.Trim() ?? string.Empty;
        rule.TriggerPhrase = TriggerPhraseBox.Text?.Trim() ?? string.Empty;
        rule.OutputTemplate = OutputTemplateBox.Text ?? string.Empty;
        rule.TargetMode = (RuleModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Ticket";
        FormatRulesList.Items.Refresh();
    }

    private void AddFormatRule_Click(object sender, RoutedEventArgs e)
    {
        var novo = new TriggerFormatRule
        {
            Name = $"Novo Gatilho {_formatRules.Count + 1}",
            TargetMode = "FreeText",
            TriggerPhrase = "Panda, novo comando",
            OutputTemplate = "# {titulo}\n\n{paragrafo_1}"
        };
        _formatRules.Add(novo);
        FormatRulesList.SelectedItem = novo;
        FeedbackText.Text = "Novo gatilho adicionado à lista. Edite e clique em Salvar.";
    }

    private void RemoveFormatRule_Click(object sender, RoutedEventArgs e)
    {
        if (FormatRulesList.SelectedItem is not TriggerFormatRule rule)
            return;

        _formatRules.Remove(rule);
        if (_formatRules.Count > 0)
            FormatRulesList.SelectedIndex = 0;
        FeedbackText.Text = "Gatilho removido.";
    }

    private void ResetFormatRules_Click(object sender, RoutedEventArgs e)
    {
        _formatRules.Clear();
        foreach (var rule in PetAiPipelineConfig.CreateDefaultFormatRules())
            _formatRules.Add(rule);
        if (_formatRules.Count > 0)
            FormatRulesList.SelectedIndex = 0;
        FeedbackText.Text = "Array de gatilhos padrão restaurado.";
    }

    private void OpenFishAudioFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = string.IsNullOrWhiteSpace(FishSaveDirectoryBox.Text)
                ? FishAudioTtsService.DefaultSaveDirectory
                : FishSaveDirectoryBox.Text.Trim();
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            FeedbackText.Text = $"Não foi possível abrir a pasta de áudios: {ex.Message}";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(TemperatureBox.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var temp) ||
            !double.IsFinite(temp) || temp is < 0 or > 1)
        {
            FeedbackText.Text = "Informe uma temperatura entre 0 e 1.";
            return;
        }

        var style = (StyleCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "Conservative"
            ? ProofreadStyle.Conservative
            : ProofreadStyle.Fluent;

        var glossary = GlossaryBox.Text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        var config = new PetAiPipelineConfig
        {
            FileSnapshot = _loadedConfig.FileSnapshot,
            AllowKnowledgeFallback = _loadedConfig.AllowKnowledgeFallback,
            PrimaryModel = PrimaryModelCombo.Text?.Trim() ?? string.Empty,
            KeepAlive = string.IsNullOrWhiteSpace(KeepAliveCombo.Text) ? "10m" : KeepAliveCombo.Text.Trim(),
            Proofreader = new ProofreaderStageConfig
            {
                Enabled = EnabledCheck.IsChecked == true,
                AutoRunAfterTranscription = AutoRunCheck.IsChecked == true,
                Model = ProofreaderModelCombo.Text?.Trim() ?? string.Empty,
                Temperature = temp,
                KeepAlive = string.IsNullOrWhiteSpace(KeepAliveCombo.Text) ? "10m" : KeepAliveCombo.Text.Trim(),
                Style = style,
                CustomSystemPrompt = PromptBox.Text?.Trim() ?? string.Empty,
                GlossaryHints = glossary
            },
            EnableInlineFormattingRules = EnableInlineRulesCheck.IsChecked == true,
            InlineFormatRules = VoiceFormattingRuleEngine.ParseRulesFromLines(InlineRulesBox.Text),
            FishAudio = new FishAudioConfig
            {
                ApiKey = FishApiKeyBox.Password.Trim(),
                Model = string.IsNullOrWhiteSpace(FishModelBox.Text) ? FishAudioTtsService.DefaultModel : FishModelBox.Text.Trim(),
                ReferenceId = string.IsNullOrWhiteSpace(FishReferenceIdBox.Text) ? FishAudioTtsService.DefaultReferenceId : FishReferenceIdBox.Text.Trim(),
                Format = _loadedConfig.FishAudio.Format,
                SaveDirectory = FishSaveDirectoryBox.Text?.Trim() ?? string.Empty,
                EnablePromptFormatting = FishEnablePromptFormatCheck.IsChecked == true,
                NormalizeLoudness = FishNormalizeLoudnessCheck.IsChecked == true,
                ListIntensity = Enum.TryParse<FishAudioListIntensity>(
                    (FishListIntensityCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString(),
                    out var parsedIntensity)
                    ? parsedIntensity
                    : FishAudioListIntensity.Moderate,
                CustomListTags = FishCustomListTagsBox.Text?.Trim() ?? string.Empty
            },
            FormatRules = _formatRules
                .Where(r => !string.IsNullOrWhiteSpace(r.TriggerPhrase))
                .Select(r => new TriggerFormatRule
                {
                    Name = string.IsNullOrWhiteSpace(r.Name) ? "Regra personalizada" : r.Name.Trim(),
                    TargetMode = r.TargetMode,
                    TriggerPhrase = r.TriggerPhrase.Trim(),
                    OutputTemplate = r.OutputTemplate?.Trim() ?? string.Empty
                })
                .ToList()
        };

        try
        {
            PetAiPipelineConfigStore.Save(config);
            _loadedConfig = config;
            SavedConfig = config;
            FeedbackText.Text = "Configurações das IAs salvas.";
        }
        catch (PetAiConfigurationException error)
        {
            FeedbackText.Text = error.Message;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

