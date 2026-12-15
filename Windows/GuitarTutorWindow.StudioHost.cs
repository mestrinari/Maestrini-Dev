using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using MaestriniDev.Services;
using MaestriniDev.Windows.MusicStudio;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class GuitarTutorWindow
{
    private readonly Dictionary<MusicStudioModule, FrameworkElement> _detachedModules = [];
    private DependencyPropertyDescriptor? _statusTextDescriptor;
    private DependencyPropertyDescriptor? _audioLabelDescriptor;
    private EventHandler? _studioTextChangedHandler;

    internal bool IsDetachedStudioHost { get; private set; }
    internal Func<Window?>? DialogOwnerResolver { get; set; }
    private Window? ActiveDialogOwner => DialogOwnerResolver?.Invoke() ?? (IsLoaded && IsVisible ? this : null);

    internal event Action<MusicStudioModule>? ModuleFocusRequested;
    internal event EventHandler? StudioStateChanged;

    internal string StudioActiveAudioName =>
        string.IsNullOrWhiteSpace(_audioPath) ? "Nenhum áudio carregado" : Path.GetFileName(_audioPath);

    internal string StudioStatusText =>
        string.IsNullOrWhiteSpace(StatusText.Text) ? "Pronto" : StatusText.Text;

    internal bool StudioIsIdle => IsIdle;
    internal bool StudioIsRecording => _recording;
    internal bool StudioIsLiveTunerRunning => _liveTuner.IsRunning;
    internal bool StudioIsLoopEnabled => BeatPreviewLoop.IsChecked == true;

    internal static GuitarTutorWindow CreateDetachedStudioHost()
    {
        var host = new GuitarTutorWindow
        {
            IsDetachedStudioHost = true,
            ShowInTaskbar = false
        };
        WindowPip.SetEnabled(host, false);

        host.MainTabs.SelectionChanged += host.OnDetachedMainTabsSelectionChanged;
        host.AttachStudioDescriptors();
        return host;
    }

    private void OnDetachedMainTabsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MainTabs))
            return;

        if (MusicStudioModules.TryFromTabIndex(MainTabs.SelectedIndex, out var module))
            ModuleFocusRequested?.Invoke(module);
    }

    private void AttachStudioDescriptors()
    {
        if (_studioTextChangedHandler is not null)
            return;

        _studioTextChangedHandler = (_, _) => RaiseStudioStateChanged();
        _statusTextDescriptor = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
        _audioLabelDescriptor = _statusTextDescriptor;
        _statusTextDescriptor?.AddValueChanged(StatusText, _studioTextChangedHandler);
        _audioLabelDescriptor?.AddValueChanged(AudioLabel, _studioTextChangedHandler);
    }

    private void DetachStudioDescriptors()
    {
        if (_studioTextChangedHandler is null)
            return;

        _statusTextDescriptor?.RemoveValueChanged(StatusText, _studioTextChangedHandler);
        _audioLabelDescriptor?.RemoveValueChanged(AudioLabel, _studioTextChangedHandler);
        _statusTextDescriptor = null;
        _audioLabelDescriptor = null;
        _studioTextChangedHandler = null;
    }

    private void RaiseStudioStateChanged() => StudioStateChanged?.Invoke(this, EventArgs.Empty);

    private bool? ShowFileDialog(CommonDialog dialog) =>
        ActiveDialogOwner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();

    private MessageBoxResult ShowOwnedMessageBox(
        string message,
        string caption,
        MessageBoxButton button,
        MessageBoxImage icon,
        MessageBoxResult defaultResult = MessageBoxResult.None) =>
        ActiveDialogOwner is { } owner
            ? MessageBox.Show(owner, message, caption, button, icon, defaultResult)
            : MessageBox.Show(message, caption, button, icon, defaultResult);

    private void AssignOwner(Window child)
    {
        if (ActiveDialogOwner is { } owner)
            child.Owner = owner;
    }

    internal FrameworkElement DetachModuleContent(MusicStudioModule module)
    {
        if (_detachedModules.TryGetValue(module, out var cached))
            return cached;

        FrameworkElement content;
        if (module == MusicStudioModule.SessionInput)
        {
            if (SessionHeaderPanel.Parent is Panel parent)
                parent.Children.Remove(SessionHeaderPanel);

            SessionHeaderPanel.Margin = new Thickness(12);
            AttachLocalNameScope(SessionHeaderPanel);
            content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = SessionHeaderPanel
            };
        }
        else
        {
            var descriptor = MusicStudioModules.Get(module);
            if (descriptor.TabIndex is not { } tabIndex || tabIndex < 0 || tabIndex >= MainTabs.Items.Count)
                throw new ArgumentOutOfRangeException(nameof(module), $"Módulo sem aba associada: {module}");

            var tabItem = (TabItem)MainTabs.Items[tabIndex];
            if (tabItem.Content is not FrameworkElement tabContent)
                throw new InvalidOperationException($"Conteúdo da aba {module} já foi destacado ou é nulo.");

            tabItem.Content = null;
            AttachLocalNameScope(tabContent);
            content = tabContent;
        }

        _detachedModules[module] = content;
        return content;
    }

    private static void AttachLocalNameScope(FrameworkElement root)
    {
        var scope = NameScope.GetNameScope(root) as NameScope ?? new NameScope();
        NameScope.SetNameScope(root, scope);
        RegisterNamedDescendants(root, scope);
    }

    private static void RegisterNamedDescendants(DependencyObject node, INameScope scope)
    {
        if (node is FrameworkElement element && !string.IsNullOrWhiteSpace(element.Name))
        {
            if (scope.FindName(element.Name) is null)
                scope.RegisterName(element.Name, element);
        }

        foreach (var child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is DependencyObject depChild)
                RegisterNamedDescendants(depChild, scope);
        }
    }

    internal void StudioOpenWav() => Open_Click(this, new RoutedEventArgs());

    internal void StudioToggleRecord()
    {
        if (_recording)
            Stop_Click(this, new RoutedEventArgs());
        else
            Record_Click(this, new RoutedEventArgs());
        RaiseStudioStateChanged();
    }

    internal void StudioAnalyze()
    {
        Analyze_Click(this, new RoutedEventArgs());
        RaiseStudioStateChanged();
    }

    internal void StudioCancel()
    {
        Cancel_Click(this, new RoutedEventArgs());
        RaiseStudioStateChanged();
    }

    internal void StudioToggleLiveTuner()
    {
        LiveTuner_Click(this, new RoutedEventArgs());
        RaiseStudioStateChanged();
    }

    internal void StudioToggleBeatGuide()
    {
        if (_audioPreview == AudioPreview.BeatGuide)
            PauseBeatGuide_Click(this, new RoutedEventArgs());
        else
            PlayBeatGuide_Click(this, new RoutedEventArgs());
        RaiseStudioStateChanged();
    }

    internal void StudioToggleBeatLoop()
    {
        BeatPreviewLoop.IsChecked = BeatPreviewLoop.IsChecked != true;
        RaiseStudioStateChanged();
    }

    internal void StudioStopAllAudio()
    {
        StopLiveTuner();
        StopAudioPlayback();
        StopSpeaking();
        StatusText.Text = "Áudio, afinador e voz parados.";
        UpdateButtons();
        RaiseStudioStateChanged();
    }

    internal void StudioOpenKnowledgeBase() => OpenKnowledgeBase_Click(this, new RoutedEventArgs());
    internal void StudioOpenStemMixer() => OpenStemMixer_Click(this, new RoutedEventArgs());
    internal void StudioOpenConverter() => ConvertMedia_Click(this, new RoutedEventArgs());
    internal void StudioCheckEngines() => Health_Click(this, new RoutedEventArgs());
    internal void StudioExportPdf() => ExportPdf_Click(this, new RoutedEventArgs());
    internal void StudioExportMusicXml() => ExportMusicXml_Click(this, new RoutedEventArgs());
    internal void StudioExportJson() => ExportTranscriptionJson_Click(this, new RoutedEventArgs());
    internal void StudioExportBeatGuide() => ExportBeatGuide_Click(this, new RoutedEventArgs());
    internal void StudioExportAnalysisReport() => ExportAnalysisReport_Click(this, new RoutedEventArgs());

    internal async Task<bool> ShutdownDetachedHostAsync()
    {
        MainTabs.SelectionChanged -= OnDetachedMainTabsSelectionChanged;
        DetachStudioDescriptors();

        var closed = await RequestCloseAsync();
        if (!_isClosed)
        {
            StopWorkForClose();
            if (!_isClosed)
                Close();
        }
        return closed || _isClosed;
    }
}

