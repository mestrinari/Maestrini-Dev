using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor.Knowledge;
using MaestriniDev.Services.PetAi;

namespace MaestriniDev.Windows;

public partial class PetAiConfigWindow : Window
{
    public bool Saved { get; private set; }

    public PetAiConfigWindow()
    {
        InitializeComponent();
        LoadConfig();
        _ = LoadOllamaModelsAsync();
    }

    private void LoadConfig()
    {
        var cfg = PetAiPipelineConfigStore.Load();
        PrimaryModelCombo.Text = cfg.PrimaryModel;
        KeepAliveCombo.Text = cfg.KeepAlive;

        EnabledCheck.IsChecked = cfg.Proofreader.Enabled;
        AutoRunCheck.IsChecked = cfg.Proofreader.AutoRunAfterTranscription;
        ProofreaderModelCombo.Text = cfg.Proofreader.Model;
        StyleCombo.SelectedIndex = cfg.Proofreader.Style == ProofreadStyle.Conservative ? 1 : 0;
        TemperatureBox.Text = cfg.Proofreader.Temperature.ToString("0.0#", CultureInfo.InvariantCulture);
        PromptBox.Text = cfg.Proofreader.CustomSystemPrompt;
        GlossaryBox.Text = string.Join(Environment.NewLine, cfg.Proofreader.GlossaryHints);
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

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(TemperatureBox.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var temp))
            temp = 0.1;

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
            PrimaryModel = PrimaryModelCombo.Text?.Trim() ?? string.Empty,
            KeepAlive = string.IsNullOrWhiteSpace(KeepAliveCombo.Text) ? "10m" : KeepAliveCombo.Text.Trim(),
            Proofreader = new ProofreaderStageConfig
            {
                Enabled = EnabledCheck.IsChecked == true,
                AutoRunAfterTranscription = AutoRunCheck.IsChecked == true,
                Model = ProofreaderModelCombo.Text?.Trim() ?? string.Empty,
                Temperature = Math.Clamp(temp, 0.0, 1.0),
                KeepAlive = string.IsNullOrWhiteSpace(KeepAliveCombo.Text) ? "10m" : KeepAliveCombo.Text.Trim(),
                Style = style,
                CustomSystemPrompt = PromptBox.Text?.Trim() ?? string.Empty,
                GlossaryHints = glossary
            }
        };

        PetAiPipelineConfigStore.Save(config);
        Saved = true;
        FeedbackText.Text = "Configurações das IAs salvas.";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

