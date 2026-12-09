using System;
using System.Collections.Generic;
using Maestrini.Setup.Core.Contracts;

namespace Maestrini.Setup.Core.StateMachine;

public sealed class SetupStateMachine
{
    private static readonly Dictionary<SetupState, HashSet<SetupState>> AllowedTransitions = new()
    {
        [SetupState.Initializing] = [SetupState.Preflight, SetupState.Failed],
        [SetupState.Preflight] = [SetupState.Configuring, SetupState.Failed, SetupState.RestartRequired],
        [SetupState.Configuring] = [SetupState.Ready, SetupState.Canceled, SetupState.Failed],
        [SetupState.Ready] = [SetupState.Configuring, SetupState.Staging, SetupState.Canceled],
        [SetupState.Staging] = [SetupState.Installing, SetupState.Failed, SetupState.Canceled],
        [SetupState.Installing] = [SetupState.Verifying, SetupState.Failed, SetupState.RestartRequired],
        [SetupState.Verifying] = [SetupState.Succeeded, SetupState.RestartRequired, SetupState.Failed]
    };

    public SetupState CurrentState { get; private set; } = SetupState.Initializing;

    public bool IsTerminal => CurrentState is SetupState.Succeeded
        or SetupState.RestartRequired
        or SetupState.Failed
        or SetupState.Canceled;

    public void TransitionTo(SetupState nextState)
    {
        if (IsTerminal)
            throw new InvalidOperationException($"Não é possível transicionar a partir do estado terminal '{CurrentState}'.");

        if (!AllowedTransitions.TryGetValue(CurrentState, out var allowed) || !allowed.Contains(nextState))
            throw new InvalidOperationException($"Transição inválida: '{CurrentState}' -> '{nextState}'.");

        CurrentState = nextState;
    }
}

