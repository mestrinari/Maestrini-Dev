using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MaestriniDev.Services;

namespace MaestriniDev.Windows.VoiceStudio;

public sealed class PetVoicePipWindow : Window
{
    private readonly PetVoiceWindow _host;
    private readonly TextBlock _voiceText;
    private readonly TextBlock _statusText;
    private readonly Button _cancelButton;
    private bool _allowClose;

    public PetVoiceStudioModule Module { get; }
    public event EventHandler? VisibilityStateChanged;

    public PetVoicePipWindow(
        PetVoiceStudioModuleDescriptor descriptor,
        PetVoiceWindow host,
        FrameworkElement moduleContent,
        Action onFocusCube)
    {
        Module = descriptor.Module;
        _host = host;

        Title = descriptor.WindowTitle;
        Width = descriptor.DefaultWidth;
        Height = descriptor.DefaultHeight;
        MinWidth = descriptor.MinWidth;
        MinHeight = descriptor.MinHeight;
        Background = Brush("#101B2B");
        Foreground = Brushes.White;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.Manual;

        WindowPip.SetEnabled(this, true);

        Resources[typeof(CheckBox)] = CreateWhiteForegroundStyle(typeof(CheckBox));
        Resources[typeof(RadioButton)] = CreateWhiteForegroundStyle(typeof(RadioButton));
        Resources[typeof(Expander)] = CreateWhiteForegroundStyle(typeof(Expander));

        var root = new DockPanel { LastChildFill = true };

        var statusBar = new Border
        {
            Background = Brush("#0C1728"),
            BorderBrush = Brush("#27415F"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(8, 4, 8, 4)
        };
        DockPanel.SetDock(statusBar, Dock.Bottom);

        var barLayout = new DockPanel { LastChildFill = true };

        var cubeButton = new Button
        {
            Content = "Cubo 3D",
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11,
            MinHeight = 24,
            Background = Brush("#1A3350"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#4A78A8"),
            Cursor = Cursors.Hand
        };
        cubeButton.Click += (_, _) => onFocusCube();
        DockPanel.SetDock(cubeButton, Dock.Right);
        barLayout.Children.Add(cubeButton);

        _cancelButton = new Button
        {
            Content = "Parar fluxo",
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11,
            MinHeight = 24,
            Background = Brush("#991B1B"),
            Foreground = Brushes.White,
            BorderBrush = Brush("#FCA5A5"),
            Cursor = Cursors.Hand,
            ToolTip = "Interromper a IA atual e cancelar as próximas etapas do fluxo",
            Visibility = Visibility.Collapsed
        };
        _cancelButton.Click += (_, _) => _host.StudioStopAiFlow();
        DockPanel.SetDock(_cancelButton, Dock.Right);
        barLayout.Children.Add(_cancelButton);

        _voiceText = new TextBlock
        {
            Foreground = Brush("#6ED8FF"),
            FontWeight = FontWeights.SemiBold,
            FontSize = 11,
            MaxWidth = 220,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0)
        };
        DockPanel.SetDock(_voiceText, Dock.Left);
        barLayout.Children.Add(_voiceText);

        _statusText = new TextBlock
        {
            Foreground = Brush("#C9DEF0"),
            FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        barLayout.Children.Add(_statusText);

        statusBar.Child = barLayout;
        root.Children.Add(statusBar);
        root.Children.Add(moduleContent);
        Content = root;

        IsVisibleChanged += (_, _) => VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
        SyncStatus(_host.StudioActiveVoiceSummary, _host.StudioStatusText, _host.StudioIsBusy, _host.StudioIsRecording, _host.StudioIsRecordingPaused, _host.StudioIsAiRunning);
    }

    public void SyncStatus(string voiceSummary, string status, bool isBusy, bool isRecording, bool isPaused = false, bool isAiRunning = false)
    {
        _voiceText.Text = isRecording ? voiceSummary : $"🎙 {voiceSummary}";
        _voiceText.Foreground = isPaused ? Brush("#FCD34D") : isRecording ? Brush("#FCA5A5") : Brush("#6ED8FF");
        _voiceText.ToolTip = voiceSummary;
        _statusText.Text = status;
        _statusText.ToolTip = status;
        _cancelButton.Content = isAiRunning ? "Parar fluxo" : "Cancelar";
        _cancelButton.Visibility = (isAiRunning || isBusy) ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetPipMode(bool active)
    {
        if (IsLoaded)
        {
            WindowPip.SetActive(this, active);
            return;
        }

        void OnLoaded(object? sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            Dispatcher.BeginInvoke(() => WindowPip.SetActive(this, active));
        }

        Loaded += OnLoaded;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_allowClose)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        Hide();
        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool ForceCloseForExit()
    {
        _allowClose = true;
        Close();
        return true;
    }

    private static Style CreateWhiteForegroundStyle(Type targetType)
    {
        var style = new Style(targetType);
        style.Setters.Add(new Setter(ForegroundProperty, Brushes.White));
        return style;
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}

