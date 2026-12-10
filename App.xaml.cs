
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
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
        private bool _exitInProgress;
        internal WindowsIntegrationSettings IntegrationSettings { get; private set; } = new();
        internal ScreenshotCoordinatorService? ScreenshotCoordinator => _screenshotCoordinator;
        internal Task PacketRecovery { get; private set; } = Task.CompletedTask;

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

            IntegrationSettings = WindowsIntegrationSettingsStore.Load();
            _startedInBackground = AppActivationCommand.Parse(e.Args, Environment.CurrentDirectory).StartBackground;

            try
            {
                _screenshotCoordinator = new ScreenshotCoordinatorService(Dispatcher, IntegrationSettings, clipboardPaused);
                if (ClipboardCacheService.IsInstanceCreated)
                    ClipboardCacheService.Instance.EstadoCapturaAlterado += OnClipboardCaptureStateChanged;
            }
            catch { }

            ConfigureMouseGestureBinding();
            EnsureTrayAndShutdownMode();

            PacketRecovery = RecoverPacketCaptureAsync();
            _activationRouter = new AppActivationRouter(Dispatcher, _screenshotCoordinator);
            _singleInstance.StartListening((args, cwd) => _activationRouter.HandleArgs(args, cwd));
            _activationRouter.HandleArgs(e.Args, Environment.CurrentDirectory);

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
            var shouldKeepTray = _startedInBackground || IntegrationSettings.KeepRunningInTray;
            if (shouldKeepTray)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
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
                ShutdownMode = ShutdownMode.OnLastWindowClose;
            }
        }

        internal async void RequestExit()
        {
            if (_exitInProgress)
                return;

            _exitInProgress = true;
            try
            {
                if (await TryCloseWindowsAsync(this) && !Dispatcher.HasShutdownStarted)
                    Shutdown();
            }
            catch (Exception error)
            {
                MessageBox.Show("Não foi possível encerrar o aplicativo. " + error.Message,
                    "Falha ao encerrar", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _exitInProgress = false;
            }
        }

        internal static async Task<bool> TryCloseWindowsAsync(Application application)
        {
            while (application.Windows.OfType<Window>()
                // Closing an owner can bypass the Closing event of its owned windows.
                .Where(window => window.OwnedWindows.Count == 0)
                .OrderBy(window => window is PetWindow ? 2 : window is WorkflowsWindow ? 1 : 0)
                .FirstOrDefault() is { } window)
            {
                var closed = window switch
                {
                    TaskNoteWindow note => await note.RequestCloseAsync(),
                    GuitarTutorWindow guitar => await guitar.RequestCloseAsync(),
                    WorkflowsWindow workflows => await workflows.RequestCloseAsync(applicationExit: true),
                    ConsoleWindow console => await console.RequestCloseAsync(),
                    PetVoiceWindow voice => await voice.RequestCloseAsync(),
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
