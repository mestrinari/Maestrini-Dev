using System.Windows;
using System.Windows.Controls;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

/// <summary>Standalone entry point for the shared karaoke and music tools.</summary>
public sealed class PandokeDesktop : Application
{
    private readonly SemaphoreSlim _activationGate = new(1, 1);
    private Task? _workspaceRecovery;

    private PandokeDesktop()
    {
        ShutdownMode = ShutdownMode.OnLastWindowClose;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/Maestrini Dev;component/Resources/NativeTheme.xaml", UriKind.Relative)
        });
        StemMixerWindow.ConfigurePandokeWorkspace();
    }

    public static int Run(string[] args)
    {
        using var instance = new SingleInstanceService("Pandoke.Karaoke");
        var directory = Environment.CurrentDirectory;
        if (!instance.IsPrimary)
        {
            if (instance.TryForwardToPrimary(args, directory)) return 0;
            MessageBox.Show("O Pandoke está aberto, mas não aceitou a solicitação. Tente novamente pelo player.",
                "Pandoke", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }

        var app = new PandokeDesktop();
        instance.StartListening((forwarded, origin) =>
        {
            _ = app.Dispatcher.InvokeAsync(async () => await app.ActivateAsync(forwarded, origin));
        });
        app.Startup += async (_, _) => await app.ActivateAsync(args, directory);
        return app.Run();
    }

    internal Task EnsureEditorWorkspaceRestoredAsync() => _workspaceRecovery ??= StemMixerWindow.RestoreWorkspaceOnStartupAsync();

    private async Task ActivateAsync(string[] args, string directory)
    {
        await _activationGate.WaitAsync();
        try
        {
            if (args.Contains("--mesa", StringComparer.OrdinalIgnoreCase))
            {
                await KaraokeWindow.OpenEditorOrFocusAsync();
                return;
            }
            if (args.Contains("--laboratorio", StringComparer.OrdinalIgnoreCase))
            {
                OpenAudioLab();
                return;
            }

            var player = KaraokePlayerWindow.OpenOrFocus();
            player.Title = "Pandoke · Karaokê";
            if (player.FindName("PlayerMenu") is MenuItem menu &&
                !menu.Items.OfType<MenuItem>().Any(item => item.Name == "PandokeAudioLab"))
            {
                var lab = new MenuItem { Name = "PandokeAudioLab", Header = "Abrir laboratório de áudio" };
                lab.Click += (_, _) => OpenAudioLab();
                menu.Items.Add(lab);
            }

            var packages = AppActivationCommand.Parse(args, directory).Requests
                .Where(request => request.Kind == AppActivationKind.OpenKaraokePackage && request.FilePath is not null)
                .Select(request => request.FilePath!).ToArray();
            if (packages.Length == 0) return;
            await player.OpenPackageAsync(packages[0]);
            player.EnqueuePackages(packages.Skip(1));
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Pandoke · Karaokê", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (Windows.Count == 0) Shutdown(1);
        }
        finally { _activationGate.Release(); }
    }

    private static void OpenAudioLab()
    {
        var lab = Current.Windows.OfType<GuitarTutorWindow>().FirstOrDefault() ?? new GuitarTutorWindow();
        if (!lab.IsVisible) lab.Show();
        if (lab.WindowState == WindowState.Minimized) lab.WindowState = WindowState.Normal;
        lab.Activate();
    }
}
