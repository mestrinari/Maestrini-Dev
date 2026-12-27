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

    internal static void OpenOrFocus()
    {
        var window = Application.Current.Windows.OfType<StemMixerWindow>().FirstOrDefault(w => !w.IsEmbeddedSession && w.IsVisible) ?? new KaraokeWindow();
        window.ShowActiveKaraokePanel();
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }
}
