
using System;
using System.Windows;
using MaestriniDev.Services;

namespace Maestrini_Dev
{
    public partial class App : Application
    {
        private MousePrintGestureService? _mousePrintGesture;

        protected override void OnStartup(StartupEventArgs e)
        {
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
                    base.OnExit(e);
                }
            }
        }
    }
}
