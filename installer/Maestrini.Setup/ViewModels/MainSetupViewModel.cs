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
using MaestriniDev.Services;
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

    private string _preflightSummary = "O Panda tá testando os cabos e procurando onde deixou a palheta...";
    private bool _hasBlockingIssue;
    private bool _isAppRunning;
    private bool _isRequestingAppClose;
    private string _validationError = string.Empty;

    private double _progressPercent;
    private bool _isProgressIndeterminate = true;
    private string _currentPhaseText = "Afinando a guitarra e abrindo a mochila de código...";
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
        "1. Abertura do Show",
        "2. Passagem de Som",
        "3. Palco e Cabos",
        "4. Setlist Final",
        "5. Montando o Palco",
        "6. Bis!"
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
        0 => "Bora pro Show!",
        3 => "Solta o Play (Instalar)!",
        5 => "Fechar o Palco",
        _ => "Próximo Acorde →"
    };

    public bool CanGoBack => CurrentStep is > 0 and < 4 && !IsInstalling;
    public bool CanGoNext => CurrentStep switch
    {
        1 => !HasBlockingIssue && !_isRequestingAppClose,
        2 => string.IsNullOrEmpty(ValidationError),
        4 => false,
        _ => !IsInstalling
    };
    public bool ShowFooterButtons => CurrentStep != 4;

    public string ReviewSummaryText =>
        $"Versão do Show: {ProductVersion}\n" +
        $"Volume no talo: Geral para todos os usuários (Administrador)\n" +
        $"Palco (destino): {DestinationPath}\n" +
        $"Pedais ligados: {(BuildSelectedTasks().Count == 0 ? "nenhum (modo minimalista)" : string.Join(", ", BuildSelectedTasks()))}";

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
        RefreshPreflightCommand = new RelayCommand(() => _ = RunPreflightAsync(), () => !_isRequestingAppClose);
        CloseRunningAppCommand = new RelayCommand(() => _ = CloseRunningAppAsync(),
            () => IsAppRunning && !_isRequestingAppClose);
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

    private async Task RunPreflightAsync(string? runningAppMessage = null)
    {
        var report = await SetupEnvironmentInspector.InspectAsync(DestinationPath).ConfigureAwait(true);
        IsAppRunning = report.IsAppRunning;
        HasBlockingIssue = report.HasBlockingCondition;

        if (!string.IsNullOrWhiteSpace(report.ExistingLocation))
            DestinationPath = report.ExistingLocation.TrimEnd('\\');

        PreflightSummary =
            $"• Sistema operacional 64-bit: {(report.Is64BitOs ? "Show! Aguenta o riff" : "Ops, não rola aqui")}\n" +
            $"• Mochila offline do Panda: {(report.HasEmbeddedPackage ? "Tudo no case e conferido" : "Vazia (modo dev)")}\n" +
            $"• Panda já acordado no PC: {(report.IsAppRunning ? "Sim — fecha ele ali embaixo antes de trocar o cabo!" : "Não, tá dormindo")}\n" +
            $"• Instalação anterior: {(string.IsNullOrEmpty(report.ExistingVersion) ? "Palco zerado (instalação nova)" : $"v{report.ExistingVersion} (hora do upgrade!)")}\n" +
            $"• Espaço livre no disco: {report.FreeSpaceMb:N0} MB\n" +
            $"• Banda de IA local: Ollama ({(report.OllamaDetected ? "aquecido" : "tira um cochilo até abrir")}) | WSL ({(report.WslDetected ? "pronto no palco" : "sem WSL por aqui")})" +
            (report.IsAppRunning && runningAppMessage is not null ? "\n\n" + runningAppMessage : string.Empty);

        OnPropertyChanged(nameof(CanGoNext));
        RefreshCommandStates();
    }

    private async Task CloseRunningAppAsync()
    {
        if (_isRequestingAppClose)
            return;

        _isRequestingAppClose = true;
        OnPropertyChanged(nameof(CanGoNext));
        RefreshCommandStates();
        try
        {
            var replies = await SetupEnvironmentInspector.RequestRunningAppCloseAsync();
            var message = replies.Contains(AppShutdownReply.Declined)
                ? "O Maestrini Dev recusou o fechamento. Conclua o trabalho pendente antes de tentar novamente."
                : "O Maestrini Dev continua aberto. Confira se há um pedido de fechamento no aplicativo ou use Sair " +
                  "na bandeja. Aguarde o fechamento e confira novamente para continuar a instalação.";
            await RunPreflightAsync(message);
        }
        finally
        {
            _isRequestingAppClose = false;
            OnPropertyChanged(nameof(CanGoNext));
            RefreshCommandStates();
        }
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
        if (SetupEnvironmentInspector.IsApplicationRunning())
        {
            CurrentStep = 1;
            await RunPreflightAsync("Feche o Maestrini Dev antes de iniciar a instalação.");
            return;
        }

        IsInstalling = true;
        CurrentStep = 4;
        ProgressLogLines.Clear();
        ProgressPercent = 0;
        IsProgressIndeterminate = true;
        CurrentPhaseText = "Conferindo o hash do motor sem tropeçar nos cabos...";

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
            ResultHeadline = "Show encerrado com sucesso! O Panda já tá instalado 🤘";
            ResultDetails = $"Palco montado em: {DestinationPath}\n(E milagrosamente nenhum copo de café caiu no teclado.)\nSessão: {_sessionId}";
        }
        else if (IsRestartRequired)
        {
            ResultHeadline = "Quase lá — falta só reiniciar o amplificador (Windows)!";
            ResultDetails = result.ErrorMessage ?? "Dá um reboot no Windows pro Panda terminar de plugar tudo.";
        }
        else
        {
            ResultHeadline = "Ops! O Panda tropeçou no cabo P10 e caiu do palco 💥";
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
        RefreshPreflightCommand.RaiseCanExecuteChanged();
        CloseRunningAppCommand.RaiseCanExecuteChanged();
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

