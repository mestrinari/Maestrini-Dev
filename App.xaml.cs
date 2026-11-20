using System.Configuration;
using System.Data;
using System.Windows;

namespace Maestrini_Dev
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            try { MaestriniDev.Services.SystemProxyLease.RecoverOrphaned(); }
            catch (Exception ex) { MessageBox.Show("Não foi possível recuperar o proxy da sessão anterior: " + ex.Message, "Maestrini Dev — Rede"); }
            try { MaestriniDev.Services.TemporaryRootTrust.RecoverOrphaned(); }
            catch (Exception ex) { MessageBox.Show("Não foi possível remover o certificado temporário da sessão anterior: " + ex.Message, "Maestrini Dev — Rede"); }
            try { MaestriniDev.Services.ClipboardCacheService.Instance.IniciarMonitoramento(); }
            catch { }
            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            MaestriniDev.Services.ClipboardCacheService.Instance.PararMonitoramento();
            base.OnExit(e);
        }
    }

}
