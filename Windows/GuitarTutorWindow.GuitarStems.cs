using System.Windows;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private StemFileInfo? FindGuitarStem() =>
        StemsListBox.Items.OfType<StemFileInfo>()
            .FirstOrDefault(stem => stem.Name.Equals("guitar", StringComparison.OrdinalIgnoreCase));

    private async void SplitGuitarStereo_Click(object sender, RoutedEventArgs e)
    {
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

    internal async Task SplitGuitarStereoAsync(Func<string, CancellationToken, StemFileInfo[]> split)
    {
        if (!IsIdle || FindGuitarStem() is not { } source) return;

        var existing = StemsListBox.Items.OfType<StemFileInfo>().ToArray();

        await RunInspectionAsync(token => Task.Run(() => split(source.WindowsPath, token), token),
            () => ReferenceEquals(source, FindGuitarStem()),
            "Preparando os componentes do stem de guitarra…", "Separação de guitarra",
            text => GuitarStereoStatus.Text = text, candidates =>
            {
                var names = candidates.Select(candidate => candidate.Name).ToHashSet(StringComparer.Ordinal);
                StemsListBox.ItemsSource = existing.Where(stem => !names.Contains(stem.Name)).Concat(candidates).ToArray();
                StemsListBox.SelectedItem = candidates[0];
                return "Componentes da guitarra disponíveis. Ouça cada faixa antes de analisar.";
            }, preserveCompletedResult: true);
    }
}
