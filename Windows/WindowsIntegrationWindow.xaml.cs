using System;
using System.Windows;
using System.Windows.Controls;
using Maestrini_Dev;
using MaestriniDev.Services;

namespace MaestriniDev.Windows;

public partial class WindowsIntegrationWindow : Window
{
    public WindowsIntegrationWindow()
    {
        InitializeComponent();
        LoadState();
    }

    private void LoadState()
    {
        var settings = (Application.Current as App)?.ReloadWindowsIntegrationSettings() ?? WindowsIntegrationSettingsStore.Load();

        GlobalPrintScreenCheck.IsChecked = settings.EnableGlobalPrintScreenHotkey;
        SecondaryHotkeyCheck.IsChecked = settings.EnableSecondaryRegionHotkey;
        MouseGestureInternalCheck.IsChecked = settings.CaptureMouseGestureInternally;
        WatchClipboardCheck.IsChecked = settings.WatchWindowsSnippingClipboard;
        WatchScreenshotsFolderCheck.IsChecked = settings.WatchScreenshotsFolder;
        CopyInternalCaptureCheck.IsChecked = settings.CopyInternalCaptureToClipboard;
        KeepInTrayCheck.IsChecked = settings.KeepRunningInTray;
        PreviewDurationBox.Text = settings.PreviewDurationSeconds.ToString();

        CaptureActionCombo.SelectedIndex = settings.OnCaptureAction == ScreenshotPreviewAction.OpenDirectlyInEditor ? 1 : 0;
        FeedbackText.Text = settings.CapturePreferenceWarning ?? string.Empty;

        RefreshRegistryStatus();
    }

    private void RefreshRegistryStatus()
    {
        try
        {
            var status = WindowsIntegrationRegistryService.GetRegistrationStatus();
            AutostartCheck.IsChecked = status.AutostartEnabled;

            if (!status.IsRegistered)
                StatusTextBlock.Text = "Status: Não registrado no usuário atual (HKCU).";
            else if (!status.ExecutableMatches)
                StatusTextBlock.Text = "Status: Registrado para outro caminho de executável. Clique em 'Registrar no Windows (HKCU)' para atualizar.";
            else
                StatusTextBlock.Text = status.ContextMenuRegistered
                    ? "Status: Registrado no Windows (Abrir com, Aplicativos Padrão e Menu de Contexto ativos)."
                    : "Status: Registrado no Windows (Abrir com e Aplicativos Padrão ativos).";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = "Não foi possível ler o status do Registro: " + ex.Message;
        }

        var hotkeyReserved = (Application.Current as App)?.ScreenshotCoordinator?.PrintScreenHotkeyReservedBySystem == true;
        Win11HotkeyWarningPanel.Visibility = hotkeyReserved ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RegisterNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var options = new WindowsRegistrationOptions(
                RegisterFileAssociations: RegisterAssociationsCheck.IsChecked == true,
                RegisterContextMenu: RegisterContextMenuCheck.IsChecked == true,
                RegisterAutostart: AutostartCheck.IsChecked == true);

            WindowsIntegrationRegistryService.RegisterAllInCurrentUser(options);
            FeedbackText.Text = "Associações registradas no Windows (HKCU).";
            RefreshRegistryStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Erro ao registrar no Windows: " + ex.Message, "Integração com o Windows");
        }
    }

    private void UnregisterNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsIntegrationRegistryService.UnregisterAllFromCurrentUser();
            FeedbackText.Text = "Registros do Maestrini Dev removidos de HKCU.";
            RefreshRegistryStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Erro ao remover registros: " + ex.Message, "Integração com o Windows");
        }
    }

    private void OpenDefaultApps_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsIntegrationRegistryService.OpenWindowsDefaultAppsSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível abrir Aplicativos Padrão: " + ex.Message, "Integração com o Windows");
        }
    }

    private void OpenKeyboardSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsIntegrationRegistryService.OpenWindowsKeyboardSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Não foi possível abrir Configurações de Teclado: " + ex.Message, "Integração com o Windows");
        }
    }

    private void TestCapture_Click(object sender, RoutedEventArgs e)
    {
        var coordinator = (Application.Current as App)?.ScreenshotCoordinator;
        if (coordinator == null)
        {
            MessageBox.Show(this, "O coordenador de captura não está ativo.", "Integração com o Windows");
            return;
        }

        coordinator.CaptureRegion();
    }

    private void SaveAndApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!int.TryParse(PreviewDurationBox.Text, out var duration))
                duration = 6;
            duration = Math.Clamp(duration, 2, 30);
            PreviewDurationBox.Text = duration.ToString();

            var selectedAction = (CaptureActionCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "OpenDirectlyInEditor"
                ? ScreenshotPreviewAction.OpenDirectlyInEditor
                : ScreenshotPreviewAction.ShowPreviewPopup;

            var settings = new WindowsIntegrationSettings
            {
                EnableGlobalPrintScreenHotkey = GlobalPrintScreenCheck.IsChecked == true,
                EnableSecondaryRegionHotkey = SecondaryHotkeyCheck.IsChecked == true,
                CaptureMouseGestureInternally = MouseGestureInternalCheck.IsChecked == true,
                WatchWindowsSnippingClipboard = WatchClipboardCheck.IsChecked == true,
                WatchScreenshotsFolder = WatchScreenshotsFolderCheck.IsChecked == true,
                CopyInternalCaptureToClipboard = CopyInternalCaptureCheck.IsChecked == true,
                OnCaptureAction = selectedAction,
                PreviewDurationSeconds = duration,
                KeepRunningInTray = KeepInTrayCheck.IsChecked == true
            };

            WindowsIntegrationSettingsStore.Save(settings);
            WindowsIntegrationRegistryService.SetAutostart(AutostartCheck.IsChecked == true);
            (Application.Current as App)?.ApplyWindowsIntegrationSettings(settings);

            FeedbackText.Text = "Configurações salvas e aplicadas.";
            RefreshRegistryStatus();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Erro ao salvar configurações: " + ex.Message, "Integração com o Windows");
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

