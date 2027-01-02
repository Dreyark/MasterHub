using System.Collections.Generic;
using MasterHub.Core.Actions;
using MasterHub.Core.Timers;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Multi-state keys: which state each of them shows, and what a press does.</summary>
public partial class CanvasViewModel
{
    // per profile, page, folder and key (the identity a timer has too); in memory only, so a restart begins at the first state
    private readonly Dictionary<TimerKey, int> _stateIndexes = new();

    private void SyncStateIndex(KeyItemViewModel key)
    {
        if (key.IsMultiStateAction) key.StateIndex = _stateIndexes.GetValueOrDefault(TimerKeyOf(key.Index));
    }

    /// <summary>Makes the key show a state (counted round: after the last one comes the first) and draws it.</summary>
    internal void ShowKeyState(KeyItemViewModel key, int index)
    {
        int count = key.MultiState.States.Count;
        if (count == 0) return;

        index = ((index % count) + count) % count;
        _stateIndexes[TimerKeyOf(key.Index)] = index;
        key.StateIndex = index;
        RenderKeyVisual(key, sendToHardware: true);
    }

    private bool TryExecuteMultiStateAction(KeyItemViewModel key)
    {
        if (key.AssignedAction != DeckActionType.MultiState) return false;

        SyncStateIndex(key);
        var step = key.CurrentStateStep;
        if (step == null) return true;

        // the next state is shown first: the action may leave the page
        ShowKeyState(key, key.StateIndex + 1);
        // a power action cannot be put into a state any more, but an older profile may hold one (JetKVM): then it always asks
        if (MultiStateModel.CanBeStateAction(step.Action) || PowerActionGuard.IsDestructive(step.Action))
            ExecuteGestureBinding(key, step.Action, step.Parameter, confirmedByHold: false, alwaysAsk: true);
        return true;
    }
}
