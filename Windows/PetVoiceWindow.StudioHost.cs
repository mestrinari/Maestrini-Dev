using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using MaestriniDev.Services;
using MaestriniDev.Services.PetAi;
using MaestriniDev.Windows.VoiceStudio;
using Microsoft.Win32;

namespace MaestriniDev.Windows;

public partial class PetVoiceWindow
{
    private readonly Dictionary<PetVoiceStudioModule, FrameworkElement> _detachedModules = [];
    private EventHandler? _studioStateHandler;
    private SelectionChangedEventHandler? _studioVoiceSelectionHandler;

    internal bool IsDetachedStudioHost { get; private set; }
    internal Func<Window?>? DialogOwnerResolver { get; set; }

    private Window? ActiveDialogOwner =>
        DialogOwnerResolver?.Invoke() ?? (IsLoaded && IsVisible ? this : null);

    private bool IsVoiceSurfaceActive =>
        (IsLoaded && IsVisible) || (IsDetachedStudioHost && VoiceEngine is { IsVisible: true });

    private bool IsHardwareMonitorActive =>
        (IsVisible && HardwareMonitorExpander is { IsExpanded: true }) ||
        (IsDetachedStudioHost && HardwarePanelGrid is { IsVisible: true });

    internal event EventHandler? StudioStateChanged;

    internal string StudioActiveVoiceSummary
    {
        get
        {
            if (_recording)
                return IsRecordingPaused ? "⏸ Pausado" : "● Gravando…";

            var engine = SelectedVoiceDefinition?.Label ?? "Voz";
            var voice = PiperModel?.SelectedItem is PetLocalVoice local ? local.DisplayName : "Padrão";
            return $"{engine} · {voice}";
        }
    }

    internal string StudioStatusText =>
        string.IsNullOrWhiteSpace(Status.Text) ? "Pronto" : Status.Text;

    internal bool StudioIsBusy => !CanStartRecording;
    internal bool StudioIsRecording => _recording;
    internal bool StudioIsRecordingPaused => IsRecordingPaused;
    internal bool StudioIsAiRunning => IsAnyAiRunning;

    internal string StudioFrontHeaderText
    {
        get
        {
            if (_recording)
                return IsRecordingPaused ? "⏸ Pausado" : "● Gravando…";
            if (!CanStartRecording)
                return StudioStatusText;
            return $"🎙 {StudioActiveVoiceSummary}";
        }
    }

    internal IReadOnlyList<PetVoiceDefinition> StudioVoiceEngines => _voiceCatalog.Engines;
    internal IReadOnlyList<string> StudioVoiceRegions => WslPiperVoice.Regions;

    internal IReadOnlyList<PetLocalVoice> StudioListVoicesFor(PetVoiceEngine engine, string? region)
    {
        try
        {
            return _voiceCatalog.Find(engine)?.ListVoices(region) ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    internal (PetVoiceEngine? Engine, string Region, string VoiceId) StudioSavedDefaultVoice
    {
        get
        {
            var cfg = _pipelineConfig.DefaultVoice;
            var parsed = Enum.TryParse<PetVoiceEngine>(cfg.Engine, ignoreCase: true, out var engine) ? engine : (PetVoiceEngine?)null;
            return (parsed, cfg.Region, cfg.VoiceId);
        }
    }

    internal (PetVoiceEngine? Engine, string Region, string VoiceId) StudioCurrentVoiceSelection
    {
        get
        {
            var engine = VoiceEngine.SelectedValue is PetVoiceEngine id ? id : (PetVoiceEngine?)null;
            var region = VoiceRegion.SelectedItem as string ?? "Brasil";
            var voiceId = (PiperModel.SelectedItem as PetLocalVoice)?.Id ?? string.Empty;
            return (engine, region, voiceId);
        }
    }

    private void ApplySavedDefaultVoice()
    {
        var saved = _pipelineConfig.DefaultVoice;
        if (string.IsNullOrWhiteSpace(saved.Engine) ||
            !Enum.TryParse<PetVoiceEngine>(saved.Engine, ignoreCase: true, out var engine) ||
            _voiceCatalog.Find(engine) is not { } definition)
            return;

        if (definition.UsesRegion && !string.IsNullOrWhiteSpace(saved.Region))
        {
            var regionMatch = WslPiperVoice.Regions.FirstOrDefault(r => string.Equals(r, saved.Region, StringComparison.OrdinalIgnoreCase));
            if (regionMatch is not null)
                VoiceRegion.SelectedItem = regionMatch;
        }

        VoiceEngine.SelectedValue = engine;
        if (definition.SelectsVoice && !string.IsNullOrWhiteSpace(saved.VoiceId) &&
            PiperModel.ItemsSource is IEnumerable<PetLocalVoice> voices &&
            voices.Any(v => string.Equals(v.Id, saved.VoiceId, StringComparison.OrdinalIgnoreCase)))
        {
            var match = voices.First(v => string.Equals(v.Id, saved.VoiceId, StringComparison.OrdinalIgnoreCase));
            PiperModel.SelectedValue = match.Id;
        }
    }

    internal void StudioSelectAndSaveDefaultVoice(PetVoiceEngine engine, string? region, string? voiceId)
    {
        if (_voiceCatalog.Find(engine) is not { } definition)
            return;

        if (definition.UsesRegion && !string.IsNullOrWhiteSpace(region))
        {
            var regionMatch = WslPiperVoice.Regions.FirstOrDefault(r => string.Equals(r, region, StringComparison.OrdinalIgnoreCase));
            if (regionMatch is not null)
                VoiceRegion.SelectedItem = regionMatch;
        }

        VoiceEngine.SelectedValue = engine;
        if (definition.SelectsVoice && !string.IsNullOrWhiteSpace(voiceId))
            PiperModel.SelectedValue = voiceId;

        var effectiveRegion = VoiceRegion.SelectedItem as string ?? "Brasil";
        var effectiveVoiceId = definition.SelectsVoice
            ? ((PiperModel.SelectedItem as PetLocalVoice)?.Id ?? voiceId ?? string.Empty)
            : string.Empty;

        _pipelineConfig.DefaultVoice = new DefaultVoiceConfig
        {
            Engine = engine.ToString(),
            Region = effectiveRegion,
            VoiceId = effectiveVoiceId
        };

        try
        {
            PetAiPipelineConfigStore.Save(_pipelineConfig);
            Status.Text = $"Voz padrão do Panda definida: {StudioActiveVoiceSummary}.";
        }
        catch (PetAiConfigurationException error)
        {
            Status.Text = error.Message;
        }

        RaiseStudioStateChanged();
    }

    internal static PetVoiceWindow CreateDetachedStudioHost()
    {
        var host = new PetVoiceWindow
        {
            IsDetachedStudioHost = true,
            ShowInTaskbar = false
        };
        host.AttachStudioDescriptors();
        return host;
    }

    private void AttachStudioDescriptors()
    {
        if (_studioStateHandler is not null)
            return;

        _studioStateHandler = (_, _) => RaiseStudioStateChanged();
        StatusTextDescriptor.AddValueChanged(Status, _studioStateHandler);
        StatusTextDescriptor.AddValueChanged(AudioLabel, _studioStateHandler);
        StatusTextDescriptor.AddValueChanged(VoiceAvailability, _studioStateHandler);

        _studioVoiceSelectionHandler = (_, _) => RaiseStudioStateChanged();
        VoiceEngine.SelectionChanged += _studioVoiceSelectionHandler;
        PiperModel.SelectionChanged += _studioVoiceSelectionHandler;
    }

    private void DetachStudioDescriptors()
    {
        if (_studioStateHandler is not null)
        {
            StatusTextDescriptor.RemoveValueChanged(Status, _studioStateHandler);
            StatusTextDescriptor.RemoveValueChanged(AudioLabel, _studioStateHandler);
            StatusTextDescriptor.RemoveValueChanged(VoiceAvailability, _studioStateHandler);
            _studioStateHandler = null;
        }

        if (_studioVoiceSelectionHandler is not null)
        {
            VoiceEngine.SelectionChanged -= _studioVoiceSelectionHandler;
            PiperModel.SelectionChanged -= _studioVoiceSelectionHandler;
            _studioVoiceSelectionHandler = null;
        }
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

    internal FrameworkElement DetachModuleContent(PetVoiceStudioModule module)
    {
        if (_detachedModules.TryGetValue(module, out var cached))
            return cached;

        FrameworkElement content;
        switch (module)
        {
            case PetVoiceStudioModule.AudioCapture:
                AudioCaptureExpander.Content = null;
                AudioCapturePanel.Margin = new Thickness(12);
                AttachLocalNameScope(AudioCapturePanel);
                content = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = AudioCapturePanel
                };
                break;

            case PetVoiceStudioModule.Transcript:
                RemoveFromParent(Transcript);
                content = WrapTextBoxModule("Transcrição editável (selecionar trecho envia/lê apenas a seleção)", Transcript);
                break;

            case PetVoiceStudioModule.VoiceControls:
                RemoveFromParent(VoiceControlsPanel);
                VoiceControlsPanel.Margin = new Thickness(12);
                AttachLocalNameScope(VoiceControlsPanel);
                content = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Content = VoiceControlsPanel
                };
                break;

            case PetVoiceStudioModule.PetReply:
                RemoveFromParent(Reply);
                content = WrapTextBoxModule("Resposta do Pet (editável)", Reply);
                break;

            case PetVoiceStudioModule.LiveDraft:
                LiveDraftHostPanel.Children.Remove(HardwareMonitorExpander);
                LiveDraftHostPanel.Children.Remove(PipelineXrayExpander);
                LiveDraftBorder.Child = null;
                LiveDraftHostPanel.Margin = new Thickness(10);
                AttachLocalNameScope(LiveDraftHostPanel);
                content = LiveDraftHostPanel;
                break;

            case PetVoiceStudioModule.HardwareMonitor:
                LiveDraftHostPanel.Children.Remove(HardwareMonitorExpander);
                HardwareMonitorExpander.Content = null;
                HardwarePanelGrid.Height = double.NaN;
                HardwarePanelGrid.Margin = new Thickness(10);
                HardwareMonitorResizeThumb.Visibility = Visibility.Collapsed;
                HardwarePanelGrid.IsVisibleChanged += (_, e) =>
                {
                    if (e.NewValue is true)
                        HardwareMonitor_Tick(this, EventArgs.Empty);
                };
                AttachLocalNameScope(HardwarePanelGrid);
                content = HardwarePanelGrid;
                break;

            case PetVoiceStudioModule.PipelineXray:
                LiveDraftHostPanel.Children.Remove(PipelineXrayExpander);
                PipelineXrayExpander.Content = null;
                PipelineXrayBox.Height = double.NaN;
                PipelineXrayBox.Margin = new Thickness(10);
                AttachLocalNameScope(PipelineXrayBox);
                content = PipelineXrayBox;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(module), $"Módulo de voz desconhecido: {module}");
        }

        _detachedModules[module] = content;
        return content;
    }

    private static FrameworkElement WrapTextBoxModule(string header, TextBox box)
    {
        var panel = new DockPanel { Margin = new Thickness(10), LastChildFill = true };
        var label = new TextBlock
        {
            Text = header,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        DockPanel.SetDock(label, Dock.Top);
        panel.Children.Add(label);
        panel.Children.Add(box);
        AttachLocalNameScope(panel);
        return panel;
    }

    private static void RemoveFromParent(FrameworkElement element)
    {
        if (element.Parent is Panel panel)
            panel.Children.Remove(element);
        else if (element.Parent is ContentControl contentControl)
            contentControl.Content = null;
        else if (element.Parent is Decorator decorator)
            decorator.Child = null;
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

    internal void StudioToggleRecord()
    {
        if (_recording)
            _ = StudioFinishRecordAndConverseAsync();
        else
        {
            StartRecording();
            RaiseStudioStateChanged();
        }
    }

    internal void StudioTogglePauseRecord() => TogglePauseRecording();

    internal void StudioAbortRecord()
    {
        if (_recording)
            _ = AbortRecordingAsync();
    }

    internal void StudioStopAiFlow() => StopAiFlow();

    internal async Task StudioFinishRecordAndConverseAsync()
    {
        if (!_recording || _finalizing)
            return;

        _flowStopRequested = false;
        _studioFlowRunning = true;
        UpdateButtons();
        try
        {
            await FinishRecordingAsync(transcribe: true, forceProofread: true);
            if (_closeRequested || _flowStopRequested || !CanStartRecording)
                return;

            if (string.IsNullOrWhiteSpace(Transcript.Text))
                return;

            Transcript.SelectionLength = 0;
            _transcriptSelection = (0, 0);
            await AskAsync(forceSpeak: true, suppressModals: true);
        }
        finally
        {
            _studioFlowRunning = false;
            UpdateButtons();
        }
    }

    internal void StudioOpenWav() => Open_Click(this, new RoutedEventArgs());
    internal void StudioConvertMedia() => ConvertMedia_Click(this, new RoutedEventArgs());
    internal void StudioTranscribe() => Transcribe_Click(this, new RoutedEventArgs());
    internal void StudioProofread() => Proofread_Click(this, new RoutedEventArgs());
    internal void StudioAskPet() => Ask_Click(this, new RoutedEventArgs());
    internal void StudioSpeakReply() => Speak_Click(this, new RoutedEventArgs());
    internal void StudioReadTranscript() => ReadTranscript_Click(this, new RoutedEventArgs());
    internal void StudioReplayFish() => ReplayFish_Click(this, new RoutedEventArgs());
    internal void StudioStopSpeaking() => StopSpeaking_Click(this, new RoutedEventArgs());
    internal void StudioFormatForFish() => FormatReplyForFish_Click(this, new RoutedEventArgs());
    internal void StudioAiDirectFish() => AiDirectFish_Click(this, new RoutedEventArgs());
    internal void StudioConfigAi() => ConfigAi_Click(this, new RoutedEventArgs());
    internal void StudioStartTicket() => StartTicket_Click(this, new RoutedEventArgs());
    internal void StudioStartTask() => StartTask_Click(this, new RoutedEventArgs());
    internal void StudioStartText() => StartText_Click(this, new RoutedEventArgs());
    internal void StudioAssembleDraft() => AssembleDraft_Click(this, new RoutedEventArgs());
    internal void StudioOpenDraftInEditor() => OpenDraftInEditor_Click(this, new RoutedEventArgs());
    internal void StudioOpenDraftAsTask() => OpenDraftAsTask_Click(this, new RoutedEventArgs());
    internal void StudioSaveFishAudio() => SaveFishAudio_Click(this, new RoutedEventArgs());

    internal void StudioCancel()
    {
        if (IsAnyAiRunning || _recording)
            StudioStopAiFlow();
        else
            Cancel_Click(this, new RoutedEventArgs());
        RaiseStudioStateChanged();
    }

    internal async Task<bool> ShutdownDetachedHostAsync()
    {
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

