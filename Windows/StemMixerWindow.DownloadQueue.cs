using System.IO;
using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services.MusicTutor;
using MaestriniDev.Services.MusicTutor.Rhythm;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class StemMixerWindow
{
    private void ShowDownloadQueue()
    {
        var dialog = new Window
        {
            Title = "Fila de downloads", Owner = DialogOwner, Width = 640, Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative)
        });
        var panel = new DockPanel { Margin = new Thickness(16) };
        dialog.Content = panel;
        var label = new TextBlock { Text = "Cole um link de áudio por linha.", Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(label, Dock.Top);
        panel.Children.Add(label);
        var options = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(options, Dock.Bottom);
        panel.Children.Add(options);
        var analyze = new CheckBox { Content = "Analisar tudo antes de salvar", IsChecked = true };
        var mp3 = new CheckBox { Content = "Salvar também o áudio original em MP3", IsChecked = true };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var start = new Button { Content = "Escolher pasta e iniciar", HorizontalAlignment = HorizontalAlignment.Left };
        options.Children.Add(analyze);
        options.Children.Add(mp3);
        options.Children.Add(status);
        options.Children.Add(start);
        var links = new TextBox { AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(links);
        string[] urls = [];
        string? output = null;
        start.Click += (_, _) =>
        {
            try
            {
                urls = links.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(WslAudioDownloadService.ValidateUrl).ToArray();
                if (urls.Length == 0) throw new ArgumentException("Informe pelo menos um link.");
            }
            catch (ArgumentException error) { status.Text = error.Message; return; }
            var folder = new OpenFolderDialog { Title = "Pasta para os pacotes Panda e MP3s" };
            if (folder.ShowDialog(dialog) != true) return;
            output = folder.FolderName;
            dialog.DialogResult = true;
        };
        if (dialog.ShowDialog() == true && output is { } destination)
            _ = RunWorkspaceAsync(token => ProcessDownloadQueueAsync(urls, destination, analyze.IsChecked == true, mp3.IsChecked == true, token));
    }

    private async Task ProcessDownloadQueueAsync(string[] urls, string destination, bool analyze, bool mp3, CancellationToken token,
        Func<string, string, CancellationToken, Task<AudioUrlDownloadResult>>? download = null,
        Func<string, string, CancellationToken, Task<StemSeparationResult>>? separate = null)
    {
        var saved = 0;
        var warnings = new List<string>();
        for (var i = 0; i < urls.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var prefix = $"[{i + 1}/{urls.Length}]";
            var title = urls[i];
            StemMixerWindow? session = null;
            try
            {
                var (audio, initial, separationWarnings) = await PrepareDownloadSessionAsync(urls[i], token, download, separate);
                title = audio.Title;
                warnings.AddRange(separationWarnings.Select(message => $"{prefix} {title}: {message}"));
                var controller = new KaraokeWindow(initial);
                await AddSessionTabAsync(controller, initial, token);
                session = controller;
                session.SessionView.IsEnabled = false;
                if (analyze)
                {
                    var progress = new Progress<string>(message =>
                    {
                        if (ReferenceEquals(ActiveSession, controller) && !controller._closed)
                            _workspaceStatus!.Text = $"{prefix} {title} · {message}";
                    });
                    var hasVoice = session._vocalsTrackIndex >= 0;
                    var steps = session.BuildFullAnalysisSteps(hasVoice, hasVoice, true, true, true, true, session._packageLoadGeneration);
                    var results = await MusicAnalysisSequence.RunAsync(steps, progress, token);
                    warnings.AddRange(results.Where(result => !result.Completed)
                        .Select(result => $"{prefix} {title} · {result.Name}: {result.Message}"));
                }
                token.ThrowIfCancellationRequested();
                var stem = AvailableQueuePath(destination, title);
                var package = stem + "-panda.panda";
                _workspaceStatus!.Text = $"{prefix} {title} · salvando pacote…";
                await session.WritePackageAsync(package, bind: true);
                if (!File.Exists(package)) throw new IOException(session.KaraokeStatusText.Text);
                saved++;
                if (mp3)
                {
                    _workspaceStatus.Text = $"{prefix} {title} · convertendo áudio original para MP3…";
                    await SaveQueueMp3Async(audio.WindowsPath, stem + ".mp3", token);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { warnings.Add($"{prefix} {title}: {error.Message}"); }
            finally
            {
                if (session is not null)
                {
                    session.SessionView.IsEnabled = true;
                    if (!session._packageDirty || session._packagePath is not null)
                    {
                        if (await session.RequestCloseAsync())
                        {
                            _sessionTabs!.Items.Remove(session._sessionTab);
                            if (session._sessionTab is { } tab) tab.Content = null;
                            _hostedSessions.Remove(session);
                        }
                    }
                }
            }
        }
        _workspaceStatus!.Text = $"Fila concluída. {saved}/{urls.Length} pacote(s) salvo(s) em {destination}." +
            (warnings.Count == 0 ? "" : $" {warnings.Count} aviso(s)." + Environment.NewLine +
                string.Join(Environment.NewLine, warnings.TakeLast(5)));
        _workspaceStatus.ToolTip = warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings);
    }

    private static string AvailableQueuePath(string directory, string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = string.Concat(title.Select(character => invalid.Contains(character) ? '_' : character)).Trim(' ', '.');
        if (name.Length == 0) name = "Musica";
        if (name.Length > 100) name = name[..100].TrimEnd(' ', '.');
        var device = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (device is "CON" or "PRN" or "AUX" or "NUL" ||
            device.Length == 4 && (device.StartsWith("COM") || device.StartsWith("LPT")) && "123456789¹²³".Contains(device[3]))
            name = "_" + name;
        var candidate = Path.Combine(directory, name);
        for (var suffix = 2; File.Exists(candidate + "-panda.panda") || File.Exists(candidate + ".mp3"); suffix++)
            candidate = Path.Combine(directory, $"{name} ({suffix})");
        return candidate;
    }

    private static async Task SaveQueueMp3Async(string input, string output, CancellationToken token)
    {
        var temporary = output + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await CanonicalAudioNormalizer.RunAsync(["-hide_banner", "-loglevel", "error", "-nostdin",
                "-i", CanonicalAudioNormalizer.WorkerPath(input), "-vn", "-c:a", "libmp3lame", "-q:a", "2", "-f", "mp3",
                CanonicalAudioNormalizer.WorkerPath(temporary)], Stream.Null, 4096, token);
            File.Move(temporary, output);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
