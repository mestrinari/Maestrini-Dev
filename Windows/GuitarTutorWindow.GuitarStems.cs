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
        if (GuitarStereoModeBox.SelectedIndex is 5 or 6)
        {
            try
            {
                var references = new GuidedGuitarSeparation.References(ReadReference(true), ReadReference(false));
                var preview = GuitarStereoModeBox.SelectedIndex == 6
                    ? new GuidedGuitarSeparation.BanquetPreview(ReadSeconds(BanquetStart.Text), ReadSeconds(BanquetDuration.Text))
                    : null;
                await RunGuitarSplitAsync((path, token) => GuidedGuitarSeparation.SeparateAsync(path, references, token, preview),
                    preview?.Start);
            }
            catch (FormatException error) { GuitarStereoStatus.Text = error.Message; }
            return;
        }

        Func<string, CancellationToken, StemFileInfo[]> split;
        try
        {
            switch (GuitarStereoModeBox.SelectedIndex)
            {
                case 3:
                    var cutoff = StereoGuitarSeparation.Settings.Read(GuitarCutoffBox.Text, "Divisão", 100, 6000);
                    split = (path, token) => StereoGuitarSeparation.SeparateByTimbre(path, cutoff, token);
                    break;
                case 4:
                    split = StereoGuitarSeparation.SeparateMidSide;
                    break;
                default:
                    var settings = GuitarStereoModeBox.SelectedIndex == 0 ? null : StereoGuitarSeparation.Settings.Parse(
                        GuitarDominanceBox.Text, GuitarReductionBox.Text, GuitarWindowBox.Text, reduceCenter: GuitarStereoModeBox.SelectedIndex == 2);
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

    private static double ReadSeconds(string input)
    {
        if (!double.TryParse(input.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            throw new FormatException("Informe os tempos em segundos.");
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
            reference.Validate(audio.TotalTime.TotalSeconds);
            StartAudioPlayback(source.WindowsPath, $"referência {tag}",
                new StructuralSection(reference.Start, reference.End), guitarReference: true);
        }
        catch (Exception error) when (error is FormatException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            GuitarStereoStatus.Text = error.Message;
        }
    }

    private void ApplyDemucsPreset_Click(object sender, RoutedEventArgs e)
    {
        if (!IsIdle || sender is not System.Windows.Controls.Button { Tag: string preset }) return;
        (_aiParams.DemucsShifts, _aiParams.DemucsOverlap, _aiParams.DemucsSegmentSeconds) = preset switch
        {
            "fast" => ("0", "0.25", ""),
            "detail" => ("2", "0.35", ""),
            _ => ("1", "0.25", "")
        };
    }

    internal Task SplitGuitarStereoAsync(Func<string, CancellationToken, StemFileInfo[]> split) =>
        RunGuitarSplitAsync((path, token) => Task.Run(() => split(path, token), token));

    private async Task RunGuitarSplitAsync(Func<string, CancellationToken, Task<StemFileInfo[]>> split,
        double? previewStart = null)
    {
        if (!IsIdle || FindGuitarStem() is not { } source) return;

        var existing = StemsListBox.Items.OfType<StemFileInfo>().ToArray();
        var elapsed = Stopwatch.StartNew();

        await RunInspectionAsync(token => split(source.WindowsPath, token),
            () => ReferenceEquals(source, FindGuitarStem()),
            "Preparando os componentes do stem de guitarra…", "Separação de guitarra",
            text => GuitarStereoStatus.Text = text, candidates =>
            {
                var names = candidates.Select(candidate => candidate.Name).ToHashSet(StringComparer.Ordinal);
                StemsListBox.ItemsSource = existing.Where(stem => !names.Contains(stem.Name)).Concat(candidates).ToArray();
                StemsListBox.SelectedItem = candidates[0];
                if (previewStart is double start) StemTimeSlider.Value = start;
                return $"Componentes da guitarra disponíveis em {elapsed.Elapsed.TotalSeconds:F1} s. Ouça cada faixa antes de analisar.";
            }, preserveCompletedResult: true);
    }
}
