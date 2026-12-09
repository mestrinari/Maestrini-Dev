
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows;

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
        private Action? _mouseGestureHandler;
        internal WindowsIntegrationSettings IntegrationSettings { get; private set; } = new();
        internal ScreenshotCoordinatorService? ScreenshotCoordinator => _screenshotCoordinator;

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
                    onExit: () => Dispatcher.BeginInvoke(() => Shutdown()));
            }
            else
            {
                _trayService?.Dispose();
                _trayService = null;
                ShutdownMode = ShutdownMode.OnLastWindowClose;
            }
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
