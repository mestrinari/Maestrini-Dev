using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Maestrini.Setup.Core.Contracts;
using Maestrini.Setup.Core.Progress;
using Maestrini.Setup.Core.StateMachine;
using Maestrini.Setup.Core.Validation;
using Maestrini.Setup.Infrastructure;
using Microsoft.Win32;

namespace Maestrini.Setup.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => _execute();
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class MainSetupViewModel : INotifyPropertyChanged
{
    private readonly SetupStateMachine _stateMachine = new();
    private readonly SetupOrchestrator _orchestrator = new();
    private readonly string _sessionId = Guid.NewGuid().ToString("N");

    private int _currentStep;
    private string _destinationPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Maestrini Dev");
    private bool _desktopIcon = false;
    private bool _registerAssoc = true;
    private bool _contextMenu = true;
    private bool _autostart = false;
    private bool _launchAfterInstall = true;

    private string _preflightSummary = "Verificando ambiente...";
    private bool _hasBlockingIssue;
    private bool _isAppRunning;
    private string _validationError = string.Empty;

    private double _progressPercent;
    private bool _isProgressIndeterminate = true;
    private string _currentPhaseText = "Preparando instalação...";
    private bool _isInstalling;
    private bool _isCompleted;
    private bool _isSucceeded;
    private bool _isRestartRequired;
    private bool _isFailed;
    private string _resultHeadline = string.Empty;
    private string _resultDetails = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<string> StepTitles { get; } =
    [
        "1. Boas-vindas",
        "2. Requisitos",
        "3. Destino e Integrações",
        "4. Revisão",
        "5. Instalação",
        "6. Conclusão"
    ];

    public ObservableCollection<string> ProgressLogLines { get; } = new();

    public string ProductVersion { get; } = "1.0.0";
    public string CertificateSummary { get; } = "CN=Maestrini Dev (FEA0BA91…CED7)";

    public int CurrentStep
    {
        get => _currentStep;
        set
        {
            if (SetField(ref _currentStep, value))
            {
                OnPropertyChanged(nameof(NextButtonLabel));
                OnPropertyChanged(nameof(CanGoBack));
                OnPropertyChanged(nameof(CanGoNext));
                OnPropertyChanged(nameof(ShowFooterButtons));
                RefreshCommandStates();
            }
        }
    }

    public string DestinationPath
    {
        get => _destinationPath;
        set
        {
            if (SetField(ref _destinationPath, value))
                ValidateCurrentPlan();
        }
    }

    public bool DesktopIcon { get => _desktopIcon; set => SetField(ref _desktopIcon, value); }
    public bool RegisterAssoc { get => _registerAssoc; set => SetField(ref _registerAssoc, value); }
    public bool ContextMenu { get => _contextMenu; set => SetField(ref _contextMenu, value); }
    public bool Autostart { get => _autostart; set => SetField(ref _autostart, value); }
    public bool LaunchAfterInstall { get => _launchAfterInstall; set => SetField(ref _launchAfterInstall, value); }

    public string PreflightSummary { get => _preflightSummary; private set => SetField(ref _preflightSummary, value); }
    public bool HasBlockingIssue { get => _hasBlockingIssue; private set { if (SetField(ref _hasBlockingIssue, value)) RefreshCommandStates(); } }
    public bool IsAppRunning { get => _isAppRunning; private set => SetField(ref _isAppRunning, value); }
    public string ValidationError { get => _validationError; private set { if (SetField(ref _validationError, value)) RefreshCommandStates(); } }

    public double ProgressPercent { get => _progressPercent; private set => SetField(ref _progressPercent, value); }
    public bool IsProgressIndeterminate { get => _isProgressIndeterminate; private set => SetField(ref _isProgressIndeterminate, value); }
    public string CurrentPhaseText { get => _currentPhaseText; private set => SetField(ref _currentPhaseText, value); }
    public bool IsInstalling { get => _isInstalling; private set { if (SetField(ref _isInstalling, value)) RefreshCommandStates(); } }
    public bool IsCompleted { get => _isCompleted; private set => SetField(ref _isCompleted, value); }
    public bool IsSucceeded { get => _isSucceeded; private set => SetField(ref _isSucceeded, value); }
    public bool IsRestartRequired { get => _isRestartRequired; private set => SetField(ref _isRestartRequired, value); }
    public bool IsFailed { get => _isFailed; private set => SetField(ref _isFailed, value); }
    public string ResultHeadline { get => _resultHeadline; private set => SetField(ref _resultHeadline, value); }
    public string ResultDetails { get => _resultDetails; private set => SetField(ref _resultDetails, value); }

    public string NextButtonLabel => CurrentStep switch
    {
        0 => "Iniciar",
        3 => "Instalar Agora",
        5 => "Concluir",
        _ => "Avançar"
    };

    public bool CanGoBack => CurrentStep is > 0 and < 4 && !IsInstalling;
    public bool CanGoNext => CurrentStep switch
    {
        1 => !HasBlockingIssue,
        2 => string.IsNullOrEmpty(ValidationError),
        4 => false,
        _ => !IsInstalling
    };
    public bool ShowFooterButtons => CurrentStep != 4;

    public string ReviewSummaryText =>
        $"Versão: {ProductVersion}\n" +
        $"Escopo: Geral para todos os usuários (Administrador)\n" +
        $"Destino: {DestinationPath}\n" +
        $"Integrações: {string.Join(", ", BuildSelectedTasks())}";

    public RelayCommand NextCommand { get; }
    public RelayCommand BackCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand BrowseDestinationCommand { get; }
    public RelayCommand RefreshPreflightCommand { get; }
    public RelayCommand CloseRunningAppCommand { get; }
    public RelayCommand OpenLogsCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }

    public MainSetupViewModel()
    {
        NextCommand = new RelayCommand(ExecuteNext, () => CanGoNext);
        BackCommand = new RelayCommand(ExecuteBack, () => CanGoBack);
        CancelCommand = new RelayCommand(ExecuteCancel, () => !IsInstalling);
        BrowseDestinationCommand = new RelayCommand(BrowseDestination);
        RefreshPreflightCommand = new RelayCommand(() => _ = RunPreflightAsync());
        CloseRunningAppCommand = new RelayCommand(CloseRunningApp);
        OpenLogsCommand = new RelayCommand(OpenLogs);
        CopyDiagnosticsCommand = new RelayCommand(CopyDiagnostics);

        _ = InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        var manifest = EnginePackageExtractor.LoadManifest();
        if (manifest != null)
        {
            // Mantém versão do manifesto se disponível
        }

        _stateMachine.TransitionTo(SetupState.Preflight);
        await RunPreflightAsync().ConfigureAwait(true);

        if (_stateMachine.CurrentState == SetupState.Preflight)
            _stateMachine.TransitionTo(SetupState.Configuring);
    }

    private async Task RunPreflightAsync()
    {
        var report = await SetupEnvironmentInspector.InspectAsync(DestinationPath).ConfigureAwait(true);
        IsAppRunning = report.IsAppRunning;
        HasBlockingIssue = report.HasBlockingCondition;

        if (!string.IsNullOrWhiteSpace(report.ExistingLocation))
            DestinationPath = report.ExistingLocation.TrimEnd('\\');

        PreflightSummary =
            $"• Sistema operacional 64-bit: {(report.Is64BitOs ? "OK" : "Não suportado")}\n" +
            $"• Pacote offline embutido: {(report.HasEmbeddedPackage ? "Verificado" : "Ausente (modo desenvolvimento)")}\n" +
            $"• Maestrini Dev em execução: {(report.IsAppRunning ? "Sim — feche antes de instalar" : "Não")}\n" +
            $"• Instalação existente: {(string.IsNullOrEmpty(report.ExistingVersion) ? "Nenhuma (instalação limpa)" : $"v{report.ExistingVersion}")}\n" +
            $"• Espaço livre no volume: {report.FreeSpaceMb:N0} MB\n" +
            $"• IAs locais detectadas: Ollama ({(report.OllamaDetected ? "ativo" : "inativo/sob demanda")}) | WSL ({(report.WslDetected ? "disponível" : "não encontrado")})";

        OnPropertyChanged(nameof(CanGoNext));
        RefreshCommandStates();
    }

    private void CloseRunningApp()
    {
        SetupEnvironmentInspector.CloseRunningApp();
        _ = RunPreflightAsync();
    }

    private void BrowseDestination()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Escolha a pasta de instalação do Maestrini Dev",
            InitialDirectory = Directory.Exists(DestinationPath) ? DestinationPath : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            DestinationPath = Path.Combine(dialog.FolderName.TrimEnd('\\'), "Maestrini Dev");
    }

    private void ValidateCurrentPlan()
    {
        var plan = BuildPlan();
        var errors = InstallPlanValidator.Validate(plan);
        ValidationError = errors.Count == 0 ? string.Empty : string.Join(" ", errors);
        OnPropertyChanged(nameof(CanGoNext));
    }

    private IReadOnlyList<string> BuildSelectedTasks()
    {
        var tasks = new List<string>();
        if (DesktopIcon) tasks.Add(SetupTaskIds.DesktopIcon);
        if (RegisterAssoc) tasks.Add(SetupTaskIds.RegisterAssoc);
        if (ContextMenu) tasks.Add(SetupTaskIds.ContextMenu);
        if (Autostart) tasks.Add(SetupTaskIds.Autostart);
        return tasks;
    }

    private InstallPlan BuildPlan() => new(
        SchemaVersion: 1,
        SessionId: _sessionId,
        Operation: SetupOperation.Install,
        ProductVersion: ProductVersion,
        Destination: DestinationPath,
        Tasks: BuildSelectedTasks(),
        LaunchAfterInstall: LaunchAfterInstall);

    private void ExecuteBack()
    {
        if (CurrentStep == 3 && _stateMachine.CurrentState == SetupState.Ready)
            _stateMachine.TransitionTo(SetupState.Configuring);

        if (CurrentStep > 0)
            CurrentStep--;
    }

    private void ExecuteNext()
    {
        if (CurrentStep == 5)
        {
            if (IsSucceeded && LaunchAfterInstall)
                SetupOrchestrator.LaunchInstalledAppNonElevated(DestinationPath);
            Application.Current.Shutdown();
            return;
        }

        if (CurrentStep == 2)
        {
            ValidateCurrentPlan();
            if (!string.IsNullOrEmpty(ValidationError))
                return;

            if (_stateMachine.CurrentState == SetupState.Configuring)
                _stateMachine.TransitionTo(SetupState.Ready);

            OnPropertyChanged(nameof(ReviewSummaryText));
            CurrentStep = 3;
            return;
        }

        if (CurrentStep == 3)
        {
            _ = StartInstallationAsync();
            return;
        }

        CurrentStep++;
    }

    private async Task StartInstallationAsync()
    {
        IsInstalling = true;
        CurrentStep = 4;
        ProgressLogLines.Clear();
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        CurrentPhaseText = "Validando pacote e preparando staging...";

        var plan = BuildPlan();
        var result = await _orchestrator.ExecuteAsync(plan, _stateMachine, ev =>
        {
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                var pct = JsonlProgressReader.ComputePercent(ev.Current, ev.Maximum);
                if (pct.HasValue)
                {
                    IsProgressIndeterminate = false;
                    if (pct.Value >= ProgressPercent)
                        ProgressPercent = pct.Value;
                }
                else
                {
                    IsProgressIndeterminate = true;
                }

                if (!string.IsNullOrWhiteSpace(ev.Message))
                {
                    CurrentPhaseText = ev.Message;
                    ProgressLogLines.Add($"[{ev.Phase}] {ev.Message}");
                }
            });
        }).ConfigureAwait(true);

        IsInstalling = false;
        IsCompleted = true;
        IsSucceeded = result.Outcome == "succeeded";
        IsRestartRequired = result.RestartRequired;
        IsFailed = result.Outcome == "failed";

        if (IsSucceeded)
        {
            ResultHeadline = "Maestrini Dev instalado com sucesso!";
            ResultDetails = $"Instalado em: {DestinationPath}\nSessão: {_sessionId}";
        }
        else if (IsRestartRequired)
        {
            ResultHeadline = "Reinício necessário para concluir";
            ResultDetails = result.ErrorMessage ?? "Reinicie o Windows para finalizar a instalação.";
        }
        else
        {
            ResultHeadline = "A instalação não pôde ser concluída";
            ResultDetails = $"{result.ErrorCode}: {result.ErrorMessage}";
        }

        CurrentStep = 5;
    }

    private void ExecuteCancel()
    {
        if (IsInstalling)
            return;

        if (!_stateMachine.IsTerminal &&
            _stateMachine.CurrentState is SetupState.Configuring or SetupState.Ready)
        {
            _stateMachine.TransitionTo(SetupState.Canceled);
        }

        Application.Current.Shutdown();
    }

    private void OpenLogs()
    {
        if (!string.IsNullOrWhiteSpace(_orchestrator.LogsDirectory) && Directory.Exists(_orchestrator.LogsDirectory))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_orchestrator.LogsDirectory}\"") { UseShellExecute = true });
    }

    private void CopyDiagnostics()
    {
        Clipboard.SetText($"{ResultHeadline}\n{ResultDetails}\nLogs: {_orchestrator.LogsDirectory}");
    }

    private void RefreshCommandStates()
    {
        NextCommand.RaiseCanExecuteChanged();
        BackCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

