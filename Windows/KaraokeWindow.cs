using System.Windows;
using System.IO;
using System.Windows.Media.Imaging;
using MaestriniDev.Services.MusicTutor;

namespace MaestriniDev.Windows;

public sealed class KaraokeWindow : StemMixerWindow
{
    public KaraokeWindow() : base(Array.Empty<StemFileInfo>()) => Configure();
    internal KaraokeWindow(StemMixerSession session) : base(session) => Configure();

    private void Configure()
    {
        Title = "Panda · Karaokê";
        Width = 1320; Height = 900;
        var icon = Path.Combine(AppContext.BaseDirectory, "assets", "Cantando.ico");
        if (File.Exists(icon)) Icon = BitmapFrame.Create(new Uri(icon, UriKind.Absolute));
        ShowKaraokePanel();
    }

    internal static void OpenOrFocus() => KaraokePlayerWindow.OpenOrFocus();

    internal static async Task OpenEditorOrFocusAsync()
    {
        await EnsureEditorWorkspaceAsync();
        var window = Application.Current.Windows.OfType<StemMixerWindow>().FirstOrDefault(w => !w.IsEmbeddedSession && w.IsVisible) ?? new KaraokeWindow();
        window.ShowActiveKaraokePanel();
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    internal static Task EnsureEditorWorkspaceAsync() => Application.Current switch
    {
        Maestrini_Dev.App panda => panda.EnsureEditorWorkspaceRestoredAsync(),
        PandokeDesktop pandoke => pandoke.EnsureEditorWorkspaceRestoredAsync(),
        _ => Task.CompletedTask
    };

    internal static async Task OpenInEditorAsync(string path, CancellationToken token)
    {
        var library = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Panda", "Karaoke", "Pacotes");
        var session = await KaraokePackageImporter.ImportAsync(path, library, token);
        token.ThrowIfCancellationRequested();
        await OpenInWorkspaceAsync(new KaraokeWindow(session));
    }
}
