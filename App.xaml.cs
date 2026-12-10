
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
        private Action? _mouseGestureHandler;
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

            try
            {
                ClipboardCacheService.Instance.IniciarMonitoramento();
            }
            catch { }

            base.OnStartup(e);

            IntegrationSettings = WindowsIntegrationSettingsStore.Load();
            _startedInBackground = AppActivationCommand.Parse(e.Args, Environment.CurrentDirectory).StartBackground;

            try
            {
                _screenshotCoordinator = new ScreenshotCoordinatorService(Dispatcher, IntegrationSettings);
            }
            catch { }

            try
            {
                _mousePrintGesture = new MousePrintGestureService(Dispatcher)
                {
                    CornerSize = 80,
                    MaxDurationMs = 3000,
                    CooldownMs = 2000
                };
                ConfigureMouseGestureBinding();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Não foi possível iniciar os gestos do mouse: " + ex.Message,
                    "Maestrini Dev — Mouse"
                );
            }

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
            IntegrationSettings = settings ?? new WindowsIntegrationSettings();
            _screenshotCoordinator?.ApplySettings(IntegrationSettings);
            ConfigureMouseGestureBinding();
            EnsureTrayAndShutdownMode();
        }

        private void ConfigureMouseGestureBinding()
        {
            if (_mousePrintGesture == null)
                return;

            if (_mouseGestureHandler != null)
            {
                _mousePrintGesture.GestureTriggered -= _mouseGestureHandler;
                _mouseGestureHandler = null;
            }

            if (IntegrationSettings.CaptureMouseGestureInternally && _screenshotCoordinator != null)
            {
                _mouseGestureHandler = () => _screenshotCoordinator.CaptureRegion();
                _mousePrintGesture.GestureTriggered += _mouseGestureHandler;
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
                                ClipboardCacheService.Instance.Dispose();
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
