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
        0 => new(EngineExitClassification.SucceededPendingVerification, "SETUP-ENGINE-000", "Motor terminou o solo; conferindo se não sobrou parafuso solto."),
        1 => new(EngineExitClassification.InitializationFailed, "SETUP-ENGINE-001", "O Panda tropeçou antes mesmo de subir no palco (falha ao iniciar o motor)."),
        2 => new(EngineExitClassification.CanceledBeforeInstall, "SETUP-ENGINE-002", "Show cancelado antes da primeira nota — nada foi alterado no PC."),
        3 => new(EngineExitClassification.PreparationFailed, "SETUP-ENGINE-003", "Deu ruim na passagem de som (falha na preparação da instalação)."),
        4 => new(EngineExitClassification.FatalInstallError, "SETUP-ENGINE-004", "A corda Mi estourou no meio do riff (erro fatal ao copiar arquivos)."),
        5 => new(EngineExitClassification.CanceledDuringInstall, "SETUP-ENGINE-005", "Alguém puxou o cabo da tomada no meio do show (cancelado durante a cópia)."),
        6 => new(EngineExitClassification.TerminatedByDebugger, "SETUP-ENGINE-006", "O segurança tirou o motor do palco à força."),
        7 => new(EngineExitClassification.PreconditionFailed, "SETUP-ENGINE-007", "O amplificador não ligou: faltou alguma pré-condição no sistema."),
        8 => new(EngineExitClassification.PreconditionRestartRequired, "SETUP-ENGINE-008", "O Windows tá pedindo um reboot antes do Panda começar a tocar."),
        3010 => new(EngineExitClassification.RestartRequired, "SETUP-ENGINE-3010", "Show quase fechado! Reinicie o Windows para o Panda terminar de plugar os cabos."),
        1223 => new(EngineExitClassification.UacDenied, "SETUP-SECURITY-1223", "Você negou o pedido de administrador (UAC) — o Panda ficou barrado na portaria."),
        _ => new(EngineExitClassification.Unknown, $"SETUP-ENGINE-{exitCode}", $"O Panda apertou um pedal misterioso e o motor respondeu com o código {exitCode}.")
    };
}

