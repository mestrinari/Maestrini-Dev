using System;
using System.Collections.Generic;

namespace Maestrini.Setup.Core.Contracts;

public enum SetupState
{
    Initializing,
    Preflight,
    Configuring,
    Ready,
    Staging,
    Installing,
    Verifying,
    Succeeded,
    RestartRequired,
    Failed,
    Canceled
}

public enum SetupOperation
{
    Install,
    Upgrade,
    Reinstall
}

public static class SetupTaskIds
{
    public const string DesktopIcon = "desktopicon";
    public const string RegisterAssoc = "registerassoc";
    public const string ContextMenu = "contextmenu";
    public const string Autostart = "autostart";

    public static IReadOnlySet<string> AllAllowed { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        DesktopIcon,
        RegisterAssoc,
        ContextMenu,
        Autostart
    };

    public static IReadOnlyList<string> DefaultTasks { get; } =
    [
        DesktopIcon,
        RegisterAssoc,
        ContextMenu
    ];
}

public sealed record InstallPlan(
    int SchemaVersion,
    string SessionId,
    SetupOperation Operation,
    string ProductVersion,
    string Destination,
    IReadOnlyList<string> Tasks,
    bool LaunchAfterInstall);

public sealed record ProgressEvent(
    int SchemaVersion,
    long Sequence,
    string Type,
    string Phase,
    long Current,
    long Maximum,
    string? Message);

public enum EngineExitClassification
{
    SucceededPendingVerification,
    InitializationFailed,
    CanceledBeforeInstall,
    PreparationFailed,
    FatalInstallError,
    CanceledDuringInstall,
    TerminatedByDebugger,
    PreconditionFailed,
    PreconditionRestartRequired,
    RestartRequired,
    UacDenied,
    Unknown
}

public sealed record SetupResult(
    int SchemaVersion,
    string SessionId,
    string Operation,
    string Outcome,
    int EngineExitCode,
    bool RestartRequired,
    bool VerificationPassed,
    string? ErrorCode,
    string? ErrorMessage,
    long DurationMs,
    IReadOnlyList<string> Warnings);

