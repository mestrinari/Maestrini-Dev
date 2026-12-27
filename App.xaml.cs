
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows;
using MaestriniDev.Windows.TaskNotes;

namespace Maestrini_Dev
{
    public partial class App : Application
    {
        private MousePrintGestureService? _mousePrintGesture;
        private SingleInstanceService? _singleInstance;
        private ScreenshotCoordinatorService? _screenshotCoordinator;
        private AppActivationRouter? _activationRouter;
        private SystemTrayService? _trayService;
        private bool _startedInBackground;
        private AppExitCoordinator? _exitCoordinator;
        private CancellationTokenSource? _shutdownPipeLifetime;
        private Task? _editorWorkspaceRecovery;
        private bool _exitCommitted;
        private bool CanActivate => !_exitCommitted && _exitCoordinator?.IsInProgress != true;
        private bool KeepTray => _startedInBackground || IntegrationSettings.KeepRunningInTray;
        private ShutdownMode ConfiguredShutdownMode => KeepTray ? ShutdownMode.OnExplicitShutdown : ShutdownMode.OnLastWindowClose;
        internal WindowsIntegrationSettings IntegrationSettings { get; private set; } = new();
        internal ScreenshotCoordinatorService? ScreenshotCoordinator => _screenshotCoordinator;
        internal Task PacketRecovery { get; private set; } = Task.CompletedTask;
        internal Task MusicWorkspaceRecovery { get; private set; } = Task.CompletedTask;

        protected override void OnStartup(StartupEventArgs e)
        {
            _singleInstance = new SingleInstanceService();
            if (!_singleInstance.IsPrimary)
            {
                _singleInstance.TryForwardToPrimary(e.Args, Environment.CurrentDirectory);
                _singleInstance.Dispose();
                _singleInstance = null;
                Shutdown(0);
                return;
            }

            try
            {
                SystemProxyLease.RecoverOrphaned();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Não foi possível recuperar o proxy da sessão anterior: " + ex.Message,
                    "Maestrini Dev — Rede"
                );
            }

            try
            {
                TemporaryRootTrust.RecoverOrphaned();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Não foi possível remover o certificado temporário da sessão anterior: " + ex.Message,
                    "Maestrini Dev — Rede"
                );
            }

            var clipboardPaused = true;
            try
            {
                var clipboard = ClipboardCacheService.Instance;
                clipboard.IniciarMonitoramento();
                clipboardPaused = clipboard.CapturaPausada;
            }
            catch { }

            base.OnStartup(e);

            try { WindowsIntegrationRegistryService.EnsureKaraokePackageRegistered(); }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Registro de .panda: {0}", error.Message); }

            IntegrationSettings = WindowsIntegrationSettingsStore.Load();
            _startedInBackground = AppActivationCommand.Parse(e.Args, Environment.CurrentDirectory).StartBackground;
            _exitCoordinator = new AppExitCoordinator(PrepareExitAsync, CompleteExit);

            try
            {
                _screenshotCoordinator = new ScreenshotCoordinatorService(Dispatcher, IntegrationSettings, clipboardPaused,
                    captureAllowed: () => CanActivate);
                if (ClipboardCacheService.IsInstanceCreated)
                    ClipboardCacheService.Instance.EstadoCapturaAlterado += OnClipboardCaptureStateChanged;
            }
            catch { }

            ConfigureMouseGestureBinding();
            EnsureTrayAndShutdownMode();

            PacketRecovery = RecoverPacketCaptureAsync();
            _activationRouter = new AppActivationRouter(Dispatcher, _screenshotCoordinator, canActivate: () => CanActivate);
            MusicWorkspaceRecovery = RestoreMusicAndActivateAsync(e.Args, Environment.CurrentDirectory);
            _singleInstance.StartListening((args, cwd) => Dispatcher.BeginInvoke(async () =>
            {
                await MusicWorkspaceRecovery;
                if (CanActivate) _activationRouter.HandleArgs(args, cwd);
            }));
            _shutdownPipeLifetime = new CancellationTokenSource();
            _ = ListenForShutdownAsync(_shutdownPipeLifetime.Token);

            _ = Task.Run(async () =>
            {
                try
                {
                    var cfg = PetChatConfiguration.Read(Environment.GetEnvironmentVariable);
                    await OllamaRuntimeService.EnsureRunningAsync(cfg.Endpoint.Port).ConfigureAwait(false);
                }
                catch
                {
                }
            });
        }

        private static async Task RecoverPacketCaptureAsync()
        {
            try { await new PacketCaptureService().RecoverPendingAsync(loadConversion: false); }
            catch (Exception error)
            {
                MessageBox.Show("A recuperação do Pktmon continua pendente. " + error.Message,
                    "Maestrini Dev — Rede", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        internal void ApplyWindowsIntegrationSettings(WindowsIntegrationSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            IntegrationSettings = settings;
            _screenshotCoordinator?.ApplySettings(IntegrationSettings);
            ConfigureMouseGestureBinding();
            EnsureTrayAndShutdownMode();
        }

        internal WindowsIntegrationSettings ReloadWindowsIntegrationSettings()
        {
            var loaded = WindowsIntegrationSettingsStore.Load();
            if (IntegrationSettings.CapturePreferenceWarning is null || loaded.CapturePreferenceWarning is not null)
                ApplyWindowsIntegrationSettings(loaded);
            if (ClipboardCacheService.IsInstanceCreated)
                ClipboardCacheService.Instance.IniciarMonitoramento();
            return IntegrationSettings;
        }

        private void OnClipboardCaptureStateChanged()
        {
            try { _screenshotCoordinator?.SetClipboardCapturePaused(ClipboardCacheService.Instance.CapturaPausada); }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Observação de imagens no clipboard: {0}", error.Message); }
        }

        private void ConfigureMouseGestureBinding()
        {
            if (!IntegrationSettings.CaptureMouseGestureInternally || _screenshotCoordinator is null)
            {
                var previous = _mousePrintGesture;
                _mousePrintGesture = null;
                previous?.Dispose();
                return;
            }

            if (_mousePrintGesture is not null) return;

            try
            {
                var gestures = new MousePrintGestureService(Dispatcher)
                {
                    CornerSize = 80,
                    MaxDurationMs = 3000,
                    CooldownMs = 2000
                };
                _mousePrintGesture = gestures;
                gestures.GestureTriggered += () =>
                {
                    if (ReferenceEquals(_mousePrintGesture, gestures) && IntegrationSettings.CaptureMouseGestureInternally)
                        _screenshotCoordinator?.CaptureRegion();
                };
            }
            catch (Exception error)
            {
                MessageBox.Show("Não foi possível iniciar os gestos do mouse: " + error.Message, "Maestrini Dev — Mouse");
            }
        }

        private void EnsureTrayAndShutdownMode()
        {
            if (CanActivate) ShutdownMode = ConfiguredShutdownMode;
            if (KeepTray)
            {
                _trayService ??= new SystemTrayService(
                    onOpenTextEditor: () => ShowOrActivateWindow<ConsoleWindow>(),
                    onOpenImageEditor: () => ShowOrActivateWindow<Page1Window>(),
                    onCaptureRegion: () => _screenshotCoordinator?.CaptureRegion(),
                    onShowPet: () => ShowOrActivateWindow<PetWindow>(),
                    onOpenSettings: () => ShowOrActivateWindow<WindowsIntegrationWindow>(),
                    onExit: () => Dispatcher.BeginInvoke(RequestExit));
            }
            else
            {
                _trayService?.Dispose();
                _trayService = null;
            }
        }

        private async Task RestoreMusicAndActivateAsync(string[] args, string cwd)
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            var plan = AppActivationCommand.Parse(args, cwd);
            if (!plan.Requests.Any(request => request.Kind == AppActivationKind.OpenKaraokePackage))
                await EnsureEditorWorkspaceRestoredAsync();
            if (CanActivate) _activationRouter?.HandleArgs(args, cwd);
        }

        internal Task EnsureEditorWorkspaceRestoredAsync() => _editorWorkspaceRecovery ??= RestoreEditorWorkspaceAsync();

        private async Task RestoreEditorWorkspaceAsync()
        {
            try { if (CanActivate) await StemMixerWindow.RestoreWorkspaceOnStartupAsync(); }
            catch (Exception error) { MessageBox.Show("Não foi possível restaurar as mesas: " + error.Message, "Panda · Sessões"); }
        }

        internal async void RequestExit()
        {
            if (_exitCoordinator is { } coordinator) await coordinator.RequestAsync();
        }

        private async Task ListenForShutdownAsync(CancellationToken stop)
        {
            try
            {
                await AppShutdownPipe.ListenAsync(respond => Dispatcher.InvokeAsync(
                    () => _exitCoordinator!.RequestAsync(respond), DispatcherPriority.Normal, stop).Task.Unwrap(), stop);
            }
            catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                System.Diagnostics.Trace.TraceWarning("Canal de saída indisponível: {0}", error.Message);
            }
        }

        private async Task<bool> PrepareExitAsync()
        {
            // The final window can close before the IPC response reaches the installer.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var approved = false;
            try
            {
                await MusicWorkspaceRecovery;
                if (_editorWorkspaceRecovery is not null) await _editorWorkspaceRecovery;
                approved = await TryCloseWindowsAsync(this);
                return approved;
            }
            catch (Exception error)
            {
                MessageBox.Show("Não foi possível encerrar o aplicativo. " + error.Message,
                    "Falha ao encerrar", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
            finally
            {
                if (!approved) ShutdownMode = ConfiguredShutdownMode;
            }
        }

        private void CompleteExit()
        {
            if (Dispatcher.HasShutdownStarted) return;
            if (Windows.Count > 0)
            {
                ShutdownMode = ConfiguredShutdownMode;
                return;
            }
            _exitCommitted = true;
            Shutdown();
        }

        internal static async Task<bool> TryCloseWindowsAsync(Application application)
        {
            while (application.Windows.OfType<Window>()
                // Closing an owner can bypass the Closing event of its owned windows.
                .Where(window => window.OwnedWindows.Count == 0)
                .Where(window => window is not StemMixerWindow mixer || !mixer.IsEmbeddedSession)
                .OrderBy(window => window is PetWindow ? 2 : window is WorkflowsWindow ? 1 : 0)
                .FirstOrDefault() is { } window)
            {
                var closed = window switch
                {
                    TaskNoteWindow note => await note.RequestCloseAsync(),
                    GuitarTutorWindow guitar => await guitar.RequestCloseAsync(),
                    MaestriniDev.Windows.MusicStudio.MusicAiCubeWindow musicCube => await musicCube.RequestCloseAsync(),
                    MaestriniDev.Windows.MusicStudio.MusicModulePipWindow musicPip => musicPip.ForceCloseForExit(),
                    StemMixerWindow mixer => await mixer.RequestCloseAsync(),
                    KaraokePlayerWindow player => await player.RequestCloseAsync(),
                    WorkflowsWindow workflows => await workflows.RequestCloseAsync(applicationExit: true),
                    ConsoleWindow console => await console.RequestCloseAsync(),
                    PetVoiceWindow voice => await voice.RequestCloseAsync(),
                    MaestriniDev.Apresentacao.Modulos.Olho.JanelaOlho olho => await olho.RequestCloseAsync(),
                    MaestriniDev.Windows.VoiceStudio.PetVoiceCubeWindow voiceCube => await voiceCube.RequestCloseAsync(),
                    MaestriniDev.Windows.VoiceStudio.PetVoicePipWindow voicePip => voicePip.ForceCloseForExit(),
                    _ => CloseWindow(application, window)
                };
                if (!closed)
                    return false;
            }

            return application.Windows.Count == 0;
        }

        private static bool CloseWindow(Application application, Window window)
        {
            window.Close();
            return !application.Windows.OfType<Window>().Contains(window);
        }

        private void ShowOrActivateWindow<TWindow>() where TWindow : Window, new()
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (!CanActivate) return;
                var existing = Windows.OfType<TWindow>().FirstOrDefault();
                var window = existing ?? new TWindow();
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
            });
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _shutdownPipeLifetime?.Cancel();
                _shutdownPipeLifetime?.Dispose();
                _mousePrintGesture?.Dispose();
            }
            finally
            {
                try
                {
                    _trayService?.Dispose();
                }
                finally
                {
                    try
                    {
                        _screenshotCoordinator?.Dispose();
                    }
                    finally
                    {
                        try
                        {
                            if (ClipboardCacheService.IsInstanceCreated)
                            {
                                ClipboardCacheService.Instance.EstadoCapturaAlterado -= OnClipboardCaptureStateChanged;
                                ClipboardCacheService.Instance.Dispose();
                            }
                        }
                        finally
                        {
                            try
                            {
                                _singleInstance?.Dispose();
                            }
                            finally
                            {
                                base.OnExit(e);
                            }
                        }
                    }
                }
            }
        }
    }
}
