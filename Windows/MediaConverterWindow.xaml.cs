using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.Media;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class MediaConverterWindow : Window
{
    private CancellationTokenSource? _conversionCts;
    private bool _applyingPreset;
    private bool _isClosed;

    public string? LastConvertedPath { get; private set; }

    public MediaConverterWindow() : this(null)
    {
    }

    public MediaConverterWindow(string? initialInputPath = null, MediaConversionPreset initialPreset = MediaConversionPreset.WavToMp3Max)
    {
        InitializeComponent();

        PresetBox.ItemsSource = FfmpegMediaConverterService.Presets;
        FormatBox.ItemsSource = FfmpegMediaConverterService.OutputFormats;

        var ffmpegPath = FfmpegMediaConverterService.ResolveFfmpegPath();
        FfmpegStatusText.Text = ffmpegPath is not null
            ? $"FFmpeg pronto: {ffmpegPath}"
            : "FFmpeg não encontrado em Tools\\FFmpeg\\ffmpeg.exe nem no PATH.";

        if (!string.IsNullOrWhiteSpace(initialInputPath) && File.Exists(initialInputPath))
            InputPathBox.Text = initialInputPath;

        PresetBox.SelectedValue = initialPreset;
        ApplySelectedPreset();
        UpdateCommandPreview();
        UpdateButtons();
    }

    private void BrowseInput_Click(object sender, RoutedEventArgs e)
    {
        if (_conversionCts is not null)
            return;

        var dialog = new OpenFileDialog
        {
            Filter = FfmpegMediaConverterService.InputDialogFilter,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        InputPathBox.Text = dialog.FileName;
        UpdateCommandPreview();
        UpdateButtons();
    }

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplySelectedPreset();
        UpdateCommandPreview();
    }

    private void ApplySelectedPreset()
    {
        if (PresetBox.SelectedItem is not MediaPresetDefinition preset || preset.Id == MediaConversionPreset.Custom)
            return;

        _applyingPreset = true;
        try
        {
            FormatBox.SelectedValue = preset.OutputExtension;
            SampleRateBox.SelectedValue = preset.SampleRateHz?.ToString(CultureInfo.InvariantCulture) ?? "";
            ChannelsBox.SelectedValue = preset.Channels?.ToString(CultureInfo.InvariantCulture) ?? "";
            QualityBox.SelectedValue = preset.Quality.ToString();
            ExtractAudioOnlyCheck.IsChecked = preset.ExtractAudioOnly;
        }
        finally
        {
            _applyingPreset = false;
        }
    }

    private void Option_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (_applyingPreset || FormatBox is null || CommandPreviewBox is null)
            return;

        if (FormatBox.SelectedItem is MediaOutputFormat fmt && fmt.Kind == MediaFormatKind.Audio)
            ExtractAudioOnlyCheck.IsChecked = true;

        UpdateCommandPreview();
        UpdateButtons();
    }

    private MediaConversionRequest BuildRequest(string outputPath)
    {
        var ext = (FormatBox.SelectedValue as string) ?? "mp3";
        int? sampleRate = int.TryParse(SampleRateBox.SelectedValue as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sr) ? sr : null;
        int? channels = int.TryParse(ChannelsBox.SelectedValue as string, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ch) ? ch : null;
        var quality = Enum.TryParse<MediaQualityPreset>(QualityBox.SelectedValue as string, out var q) ? q : MediaQualityPreset.Max;
        var extractAudio = ExtractAudioOnlyCheck.IsChecked == true;

        return new MediaConversionRequest(InputPathBox.Text.Trim(), outputPath, ext, extractAudio, sampleRate, channels, quality);
    }

    private void UpdateCommandPreview()
    {
        if (CommandPreviewBox is null || FormatBox.SelectedItem is null)
            return;

        var ext = (FormatBox.SelectedValue as string) ?? "mp3";
        var input = InputPathBox.Text.Trim();
        var suggestedOutput = string.IsNullOrWhiteSpace(input)
            ? $"saida.{ext}"
            : Path.Combine(Path.GetDirectoryName(input) ?? "", Path.GetFileNameWithoutExtension(input) + $"-convertido.{ext}");
        CommandPreviewBox.Text = FfmpegMediaConverterService.FormatCommandPreview(BuildRequest(suggestedOutput));
    }

    private async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (_conversionCts is not null || string.IsNullOrWhiteSpace(InputPathBox.Text))
            return;

        if (!File.Exists(InputPathBox.Text))
        {
            StatusText.Text = "O arquivo de entrada selecionado não existe mais.";
            return;
        }

        var ext = (FormatBox.SelectedValue as string) ?? "mp3";
        var format = FfmpegMediaConverterService.FindFormat(ext);
        var defaultOutName = Path.GetFileNameWithoutExtension(InputPathBox.Text) + "." + format.Extension;
        if (string.Equals(Path.GetFileName(InputPathBox.Text), defaultOutName, StringComparison.OrdinalIgnoreCase))
            defaultOutName = Path.GetFileNameWithoutExtension(InputPathBox.Text) + "-convertido." + format.Extension;

        var dialog = new SaveFileDialog
        {
            Filter = $"{format.Filter}|Todos os arquivos (*.*)|*.*",
            DefaultExt = "." + format.Extension,
            InitialDirectory = Path.GetDirectoryName(InputPathBox.Text),
            FileName = defaultOutName,
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        MediaConversionRequest request;
        try
        {
            request = BuildRequest(dialog.FileName);
            _ = FfmpegMediaConverterService.BuildArguments(request);
        }
        catch (Exception ex)
        {
            StatusText.Text = ex.Message;
            return;
        }

        using var cts = new CancellationTokenSource();
        _conversionCts = cts;
        UpdateButtons();
        StatusText.Text = $"Convertendo para {format.Extension.ToUpperInvariant()} com FFmpeg…";

        try
        {
            var outputPath = await FfmpegMediaConverterService.ConvertAsync(request, cts.Token);
            if (_isClosed)
                return;
            LastConvertedPath = outputPath;
            StatusText.Text = $"Conversão concluída: {Path.GetFileName(outputPath)}";
        }
        catch (OperationCanceledException)
        {
            if (!_isClosed)
                StatusText.Text = "Conversão cancelada.";
        }
        catch (Exception ex)
        {
            if (!_isClosed)
                StatusText.Text = $"Falha na conversão: {ex.Message}";
        }
        finally
        {
            _conversionCts = null;
            if (!_isClosed)
                UpdateButtons();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _conversionCts?.Cancel();

    private void OpenOutputFolder_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LastConvertedPath))
            return;
        var dir = Path.GetDirectoryName(LastConvertedPath);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateButtons()
    {
        var busy = _conversionCts is not null;
        var hasInput = !string.IsNullOrWhiteSpace(InputPathBox.Text);
        BrowseInputButton.IsEnabled = !busy;
        PresetBox.IsEnabled = !busy;
        FormatBox.IsEnabled = !busy;
        SampleRateBox.IsEnabled = !busy;
        ChannelsBox.IsEnabled = !busy;
        QualityBox.IsEnabled = !busy;
        ExtractAudioOnlyCheck.IsEnabled = !busy && FormatBox.SelectedItem is MediaOutputFormat { Kind: MediaFormatKind.Video };
        ConvertButton.IsEnabled = !busy && hasInput && FfmpegMediaConverterService.ResolveFfmpegPath() is not null;
        CancelButton.IsEnabled = busy;
        OpenOutputFolderButton.IsEnabled = !busy && !string.IsNullOrWhiteSpace(LastConvertedPath) && File.Exists(LastConvertedPath);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _isClosed = true;
        _conversionCts?.Cancel();
        base.OnClosing(e);
    }
}

