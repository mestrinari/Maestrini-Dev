using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor.Rhythm;
using NAudio.Wave;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private StemFileInfo? FindGuitarStem() =>
        StemsListBox.Items.OfType<StemFileInfo>()
            .FirstOrDefault(stem => stem.Name.Equals("guitar", StringComparison.OrdinalIgnoreCase));

    private async void SplitGuitarStereo_Click(object sender, RoutedEventArgs e)
    {
        var mode = GuitarStereoModeBox.SelectedValue as string;
        if (mode is "guided" or "banquet")
        {
            try
            {
                var references = new GuidedGuitarSeparation.References(ReadReference(true), ReadReference(false));
                var hopText = BanquetHop.SelectedValue as string
                    ?? throw new FormatException("BANQUET: selecione um salto válido (1,5 ou 3 s).");
                var preview = mode == "banquet"
                    ? new GuidedGuitarSeparation.BanquetPreview(ReadSeconds(BanquetStart.Text), ReadSeconds(BanquetDuration.Text),
                        ReadWhole(BanquetThreads.Text, "Threads BANQUET"), ReadSeconds(hopText))
                    : null;
                var mask = mode == "guided"
                    ? new GuidedGuitarSeparation.MaskSettings(ReadWhole(GuitarMaskIterations.Text, "Iterações"),
                        ReadSeconds(GuitarMaskSmoothing.Text), ReadSeconds(GuitarMaskPower.Text))
                    : null;
                await RunGuitarSplitAsync((path, token) => GuidedGuitarSeparation.SeparateAsync(path, references, token, preview, mask),
                    preview?.Start);
            }
            catch (FormatException error) { GuitarStereoStatus.Text = error.Message; }
            return;
        }

        Func<string, CancellationToken, StemFileInfo[]> split;
        try
        {
            switch (mode)
            {
                case "timbre":
                    var cutoff = StereoGuitarSeparation.Settings.Read(GuitarCutoffBox.Text, "Divisão", 100, 6000);
                    var quality = StereoGuitarSeparation.Settings.Read(GuitarTimbreQ.Text, "Fator Q", 0.4, 1.4);
                    split = (path, token) => StereoGuitarSeparation.SeparateByTimbre(path, cutoff, token, quality);
                    break;
                case "mid-side":
                    var gain = StereoGuitarSeparation.Settings.Read(GuitarSideGain.Text, "Ganho lateral", -24, 6);
                    split = (path, token) => StereoGuitarSeparation.SeparateMidSide(path, token, gain);
                    break;
                default:
                    var settings = mode switch
                    {
                        "dominant" => StereoGuitarSeparation.Settings.Parse(GuitarDominanceBox.Text, GuitarReductionBox.Text, GuitarWindowBox.Text),
                        "center" => StereoGuitarSeparation.Settings.Parse("", GuitarCenterReduction.Text, GuitarCenterWindow.Text, reduceCenter: true),
                        _ => null
                    };
                    split = (path, token) => StereoGuitarSeparation.Separate(path, settings, token);
                    break;
            }
        }
        catch (FormatException error)
        {
            GuitarStereoStatus.Text = error.Message;
            return;
        }

        await SplitGuitarStereoAsync(split);
    }

    private GuidedGuitarSeparation.Range ReadReference(bool first)
    {
        var start = (first ? GuitarAStart : GuitarBStart).Text;
        var end = (first ? GuitarAEnd : GuitarBEnd).Text;
        return new GuidedGuitarSeparation.Range(ReadSeconds(start), ReadSeconds(end));
    }

    private static int ReadWhole(string input, string label)
    {
        if (!int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"{label}: informe um número inteiro.");
        return value;
    }

    private static double ReadSeconds(string input)
    {
        if (!double.TryParse(input.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new FormatException("Informe um valor numérico válido.");
        return value;
    }

    private async void SuggestGuitarReferences_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || FindGuitarStem() is not { } source) return;
        await RunInspectionAsync(async token => new
            { References = await GuidedGuitarSeparation.SuggestAsync(source.WindowsPath, token).ConfigureAwait(false) },
            () => ReferenceEquals(source, FindGuitarStem()), "Procurando trechos de referência…", "Referências de guitarra",
            text => GuitarStereoStatus.Text = text, result =>
            {
                if (result.References is not { } references)
                    return "Resultado inconclusivo. Escolha manualmente dois trechos representativos.";
                GuitarAStart.Text = references.A.Start.ToString("R", CultureInfo.CurrentCulture);
                GuitarAEnd.Text = references.A.End.ToString("R", CultureInfo.CurrentCulture);
                GuitarBStart.Text = references.B.Start.ToString("R", CultureInfo.CurrentCulture);
                GuitarBEnd.Text = references.B.End.ToString("R", CultureInfo.CurrentCulture);
                return "Referências sugeridas. Ouça A e B antes de separar.";
            });
    }

    private void PlayGuitarReference_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || FindGuitarStem() is not { } source || sender is not Button { Tag: string tag }) return;
        try
        {
            var reference = ReadReference(tag == "A");
            using var audio = new WaveFileReader(source.WindowsPath);
            if (audio.BlockAlign <= 0 || audio.WaveFormat.SampleRate <= 0)
                throw new InvalidDataException("Arquivo WAV inválido.");
            var duration = (audio.Length / audio.BlockAlign) / (double)audio.WaveFormat.SampleRate;
            reference.Validate(duration);
            StartAudioPlayback(source.WindowsPath, $"referência {tag}",
                new StructuralSection(reference.Start, reference.End), guitarReference: true);
        }
        catch (Exception error) when (error is FormatException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GuitarStereoStatus.Text = error.Message;
        }
    }

    private void ApplyAudioPreset_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || sender is not Button { Tag: string tag } button) return;
        var parts = tag.Split(':', 2);
        if (parts.Length != 2 || !Enum.TryParse<AudioSettingsArea>(parts[0], out var area)) return;
        _aiParams.ApplyUsePreset(area, parts[1]);
        StatusText.Text = $"Ajustes aplicados: {button.Content}.";
    }

    internal Task SplitGuitarStereoAsync(Func<string, CancellationToken, StemFileInfo[]> split) =>
        RunGuitarSplitAsync((path, token) => Task.Run(() => split(path, token), token));

    private async Task RunGuitarSplitAsync(Func<string, CancellationToken, Task<StemFileInfo[]>> split,
        double? previewStart = null)
    {
        if (!IsIdle || FindGuitarStem() is not { } source) return;

        StopAudioPlayback();
        var existing = StemsListBox.Items.OfType<StemFileInfo>().ToArray();
        var elapsed = Stopwatch.StartNew();

        await RunInspectionAsync(token => split(source.WindowsPath, token),
            () => ReferenceEquals(source, FindGuitarStem()),
            "Preparando os componentes do stem de guitarra…", "Separação de guitarra",
            text => GuitarStereoStatus.Text = text, candidates =>
            {
                if (candidates.Length == 0)
                    return "Nenhuma faixa de guitarra foi gerada.";
                var names = candidates.Select(candidate => candidate.Name).ToHashSet(StringComparer.Ordinal);
                StemsListBox.ItemsSource = existing.Where(stem => !names.Contains(stem.Name)).Concat(candidates).ToArray();
                StemsListBox.SelectedItem = candidates[0];
                if (previewStart is double start) StemTimeSlider.Value = start;
                return $"Componentes da guitarra disponíveis em {elapsed.Elapsed.TotalSeconds:F1} s. Ouça cada faixa antes de analisar.";
            }, preserveCompletedResult: true);
    }
}
