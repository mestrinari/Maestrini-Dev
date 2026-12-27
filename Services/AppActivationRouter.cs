using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using MaestriniDev.Windows;
using MaestriniDev.Windows.TaskNotes;
using MaestriniDev.Services.MusicTutor;
using System.Threading;

namespace MaestriniDev.Services;

public sealed class AppActivationRouter
{
    private readonly Dispatcher _dispatcher;
    private readonly ScreenshotCoordinatorService? _screenshotCoordinator;
    private readonly Func<bool>? _canActivate;
    private readonly SemaphoreSlim _karaokeOpenGate = new(1, 1);

    public AppActivationRouter(Dispatcher dispatcher, ScreenshotCoordinatorService? screenshotCoordinator = null,
        Func<bool>? canActivate = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _screenshotCoordinator = screenshotCoordinator;
        _canActivate = canActivate;
    }

    public void HandleArgs(string[] args, string? workingDirectory = null)
    {
        var plan = AppActivationCommand.Parse(args, workingDirectory);
        _dispatcher.BeginInvoke(() => ApplyPlan(plan));
    }

    private void ApplyPlan(AppActivationPlan plan)
    {
        if (_canActivate?.Invoke() == false) return;
        foreach (var request in plan.Requests)
        {
            switch (request.Kind)
            {
                case AppActivationKind.Default:
                    OpenOrActivatePet();
                    break;

                case AppActivationKind.OpenText when !string.IsNullOrEmpty(request.FilePath):
                    OpenTextFile(request.FilePath);
                    break;

                case AppActivationKind.OpenTaskNote when !string.IsNullOrEmpty(request.FilePath):
                    OpenTaskNote(request.FilePath);
                    break;

                case AppActivationKind.OpenImage when !string.IsNullOrEmpty(request.FilePath):
                    OpenImageFile(request.FilePath);
                    break;

                case AppActivationKind.OpenImageProject when !string.IsNullOrEmpty(request.FilePath):
                    OpenImageProject(request.FilePath);
                    break;

                case AppActivationKind.OpenKaraokePackage when !string.IsNullOrEmpty(request.FilePath):
                    OpenKaraokePackage(request.FilePath);
                    break;

                case AppActivationKind.CaptureRegion:
                    if (_screenshotCoordinator != null)
                        _screenshotCoordinator.CaptureRegion();
                    else
                        TriggerCapture();
                    break;

                case AppActivationKind.CaptureFullscreen:
                    if (_screenshotCoordinator != null)
                        _screenshotCoordinator.CaptureFullscreen();
                    else
                        TriggerCapture();
                    break;
            }
        }
    }

    private async void OpenKaraokePackage(string path)
    {
        await _karaokeOpenGate.WaitAsync();
        try
        {
            if (_canActivate?.Invoke() == false) return;
            var existing = Application.Current?.Windows.OfType<StemMixerWindow>()
                .Where(window => !window.IsEmbeddedSession).OrderByDescending(window => window.IsActive).FirstOrDefault();
            if (existing is not null)
            {
                BringToFront(existing);
                existing.ShowActiveKaraokePanel();
                await existing.ImportKaraokePackageAsync(SafeFullPath(path));
                return;
            }
            var library = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Panda", "Karaoke", "Pacotes");
            var session = await KaraokePackageImporter.ImportAsync(SafeFullPath(path), library);
            if (_canActivate?.Invoke() == false) return;
            var window = new KaraokeWindow(session);
            window.ShowKaraokePanel();
            BringToFront(window);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Não foi possível abrir o pacote de karaokê. " + ex.Message,
                "Panda — Karaokê", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _karaokeOpenGate.Release(); }
    }

    private static void OpenOrActivatePet()
    {
        var existing = Application.Current?.Windows.OfType<PetWindow>().FirstOrDefault();
        if (existing != null)
        {
            BringToFront(existing);
            return;
        }

        var pet = new PetWindow();
        pet.Show();
        BringToFront(pet);
    }

    private static void OpenTextFile(string path)
    {
        var normalized = SafeFullPath(path);
        var existing = ConsoleWindow.AvailableEditors.FirstOrDefault(editor =>
            !string.IsNullOrEmpty(editor.CurrentFilePath) &&
            string.Equals(SafeFullPath(editor.CurrentFilePath), normalized, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            BringToFront(existing);
            return;
        }

        var reusable = ConsoleWindow.AvailableEditors.FirstOrDefault(editor => editor.IsEmptyUntitled);
        var window = reusable ?? new ConsoleWindow();
        if (!window.IsVisible)
            window.Show();

        window.OpenFileFromPath(normalized, confirmDiscard: false);
        BringToFront(window);
    }

    private static void OpenTaskNote(string path)
    {
        var window = TaskNoteWindow.OpenFromFile(SafeFullPath(path));
        BringToFront(window);
    }

    private static void OpenImageFile(string path)
    {
        var window = GetOrCreateImageEditor();
        if (!window.IsVisible)
            window.Show();

        window.OpenImageFromPath(SafeFullPath(path));
        BringToFront(window);
    }

    private static void OpenImageProject(string path)
    {
        var normalized = SafeFullPath(path);
        var existing = Application.Current?.Windows.OfType<Page1Window>().FirstOrDefault(win =>
            !string.IsNullOrEmpty(win.CurrentProjectPath) &&
            string.Equals(SafeFullPath(win.CurrentProjectPath), normalized, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            BringToFront(existing);
            return;
        }

        var window = GetOrCreateImageEditor();
        if (!window.IsVisible)
            window.Show();

        window.OpenProjectFromPath(normalized);
        BringToFront(window);
    }

    private static void TriggerCapture()
    {
        var window = GetOrCreateImageEditor();
        if (!window.IsVisible)
            window.Show();

        BringToFront(window);
        _ = window.TriggerCapture();
    }

    private static Page1Window GetOrCreateImageEditor()
    {
        var empty = Application.Current?.Windows.OfType<Page1Window>().FirstOrDefault(win => win.IsEmptySession);
        return empty ?? new Page1Window();
    }

    private static string SafeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return path;
        }
    }

    private static void BringToFront(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        if (!window.IsVisible)
            window.Show();

        window.Activate();

        if (!window.Topmost)
        {
            window.Topmost = true;
            window.Topmost = false;
        }
    }
}

