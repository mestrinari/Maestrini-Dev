
using System;
using System.Windows;
using MaestriniDev.Services;

namespace Maestrini_Dev
{
    public partial class App : Application
    {
        private MousePrintGestureService? _mousePrintGesture;
        private SingleInstanceService? _singleInstance;
        private AppActivationRouter? _activationRouter;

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

            try
            {
                _mousePrintGesture = new MousePrintGestureService(Dispatcher)
                {
                    CornerSize = 80,
                    MaxDurationMs = 3000,
                    CooldownMs = 2000
                };
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Não foi possível iniciar os gestos do mouse: " + ex.Message,
                    "Maestrini Dev — Mouse"
                );
            }

            _activationRouter = new AppActivationRouter(Dispatcher);
            _singleInstance.StartListening((args, cwd) => _activationRouter.HandleArgs(args, cwd));
            _activationRouter.HandleArgs(e.Args, Environment.CurrentDirectory);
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
