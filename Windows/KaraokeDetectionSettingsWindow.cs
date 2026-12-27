using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

internal sealed class KaraokeDetectionSettingsWindow : Window
{
    internal KaraokeDetectionSettings Result { get; private set; }
    internal KaraokeDetectionSettingsWindow(KaraokeDetectionSettings settings)
    {
        Result = settings; Title = "Precisão da análise musical"; Width = 540; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative) });
        var panel = new StackPanel { Margin = new Thickness(18) };
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        void Label(string text) => panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) });
        ComboBox Choice(string label, string[] values, string selected)
        { Label(label); var box = new ComboBox { ItemsSource = values, SelectedItem = selected }; panel.Children.Add(box); return box; }
        TextBox Number(string label, double value)
        { Label(label); var box = new TextBox { Text = value.ToString("G", CultureInfo.InvariantCulture) }; panel.Children.Add(box); return box; }
        Label("Ajusta a detecção no áudio. A tolerância da avaliação do canto continua separada. Os motores selecionados precisam estar instalados no WSL.");
        var chords = Choice("Motor de acordes", ["chordino", "btc"], settings.ChordEngine);
        var duration = Number("Duração mínima do acorde (s, 0.05–3)", settings.MinimumChordSeconds);
        var merge = new CheckBox { Content = "Unir acordes iguais consecutivos", IsChecked = settings.MergeChords, Margin = new Thickness(0, 8, 0, 0) }; panel.Children.Add(merge);
        var voice = Choice("Motor das notas da voz", ["swiftf0", "pesto"], settings.VocalEngine);
        var confidence = Number("Confiança mínima (0.01–0.99; maior descarta mais detecções)", settings.VocalConfidence);
        var resolution = Number("Resolução das notas (ms, 10–100; menor preserva mudanças rápidas)", settings.VocalStepSeconds * 1000);
        var min = Number("Frequência vocal mínima (Hz, 20–500)", settings.VocalMinHz);
        var max = Number("Frequência vocal máxima (Hz, acima da mínima, até 5000)", settings.VocalMaxHz);
        Label("Aumentar filtros reduz oscilações, mas pode ocultar notas curtas ou suaves. Uma resolução menor não cria informação ausente no áudio.");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap }; panel.Children.Add(status);
        var apply = new Button { Content = "Aplicar configurações", Margin = new Thickness(0, 12, 0, 0), IsDefault = true }; panel.Children.Add(apply);
        static double Read(TextBox box) => double.Parse(box.Text.Replace(',', '.'), CultureInfo.InvariantCulture);
        apply.Click += (_, _) =>
        {
            try
            {
                Result = new KaraokeDetectionSettings((string)chords.SelectedItem, Read(duration), merge.IsChecked == true,
                    (string)voice.SelectedItem, Read(confidence), Read(resolution) / 1000, Read(min), Read(max)).Validate();
                DialogResult = true;
            }
            catch (Exception error) when (error is FormatException or OverflowException) { status.Text = error.Message; }
        };
    }
}
