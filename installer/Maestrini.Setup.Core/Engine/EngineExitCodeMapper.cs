using Maestrini.Setup.Core.Contracts;

namespace Maestrini.Setup.Core.Engine;

public sealed record EngineExitMapping(
    EngineExitClassification Classification,
    string ErrorCode,
    string UserMessage);

public static class EngineExitCodeMapper
{
    public static EngineExitMapping Map(int exitCode) => exitCode switch
    {
        0 => new(EngineExitClassification.SucceededPendingVerification, "SETUP-ENGINE-000", "Motor finalizado; aguardando verificação."),
        1 => new(EngineExitClassification.InitializationFailed, "SETUP-ENGINE-001", "Falha ao inicializar o motor de instalação."),
        2 => new(EngineExitClassification.CanceledBeforeInstall, "SETUP-ENGINE-002", "Instalação cancelada antes de iniciar a cópia."),
        3 => new(EngineExitClassification.PreparationFailed, "SETUP-ENGINE-003", "Falha na preparação da instalação."),
        4 => new(EngineExitClassification.FatalInstallError, "SETUP-ENGINE-004", "Erro fatal durante a instalação dos arquivos."),
        5 => new(EngineExitClassification.CanceledDuringInstall, "SETUP-ENGINE-005", "Instalação cancelada durante a execução."),
        6 => new(EngineExitClassification.TerminatedByDebugger, "SETUP-ENGINE-006", "O processo do instalador foi encerrado externamente."),
        7 => new(EngineExitClassification.PreconditionFailed, "SETUP-ENGINE-007", "Uma pré-condição de instalação impediu o avanço."),
        8 => new(EngineExitClassification.PreconditionRestartRequired, "SETUP-ENGINE-008", "É necessário reiniciar o Windows antes de instalar."),
        3010 => new(EngineExitClassification.RestartRequired, "SETUP-ENGINE-3010", "Instalação concluída. Reinicie o Windows para finalizar."),
        1223 => new(EngineExitClassification.UacDenied, "SETUP-SECURITY-1223", "A elevação de privilégios (UAC) foi cancelada pelo usuário."),
        _ => new(EngineExitClassification.Unknown, $"SETUP-ENGINE-{exitCode}", $"O motor retornou um código inesperado ({exitCode}).")
    };
}

