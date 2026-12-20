using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Actions;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>A key with 2–8 states: it shows one, a press runs that state's action and shows the next one.</summary>
public partial class KeyItemViewModel
{
    private MultiStateModel _multiState = new();
    private string _multiStateSource = "";
    private int _stateIndex;
    private int? _editingStateSlot;

    public bool IsMultiStateAction => AssignedAction == DeckActionType.MultiState;

    public ObservableCollection<StateStepItemViewModel> StateItems { get; } = new();

    /// <summary>The states saved in the action parameter.</summary>
    public MultiStateModel MultiState
    {
        get
        {
            SyncStateItems();
            return _multiState;
        }
    }

    /// <summary>Which state the key shows now (from 0). It is not saved: the canvas remembers it per key while the app runs.</summary>
    public int StateIndex
    {
        get => _stateIndex;
        set
        {
            _stateIndex = Math.Max(0, value);
            MarkCurrentState();
        }
    }

    public KeyStateStep? CurrentStateStep
    {
        get
        {
            if (!IsMultiStateAction) return null;
            var states = MultiState.States;
            return states.Count == 0 ? null : states[StateIndex % states.Count];
        }
    }

    public bool CanAddState => StateItems.Count < MultiStateModel.MaxStates;
    public bool CanRemoveState => StateItems.Count > MultiStateModel.MinStates;

    /// <summary>The state whose action is being chosen in the Action library (from 0), or <c>null</c>.</summary>
    public int? EditingStateSlot
    {
        get => _editingStateSlot;
        set => SetField(ref _editingStateSlot, value);
    }

    /// <summary>Asks the canvas to show a state (it keeps the position and draws the key).</summary>
    public Action<KeyItemViewModel, int>? ShowStateRequested { get; set; }

    /// <summary>What a key gets when the action is chosen: two empty states, the second one green so that pressing is seen at once.</summary>
    private static string NewMultiStateParameter() => new MultiStateModel
    {
        States = { new KeyStateStep(), new KeyStateStep { BackgroundColorHex = "#2E7D32" } }
    }.ToParameterString();

    /// <summary>Rebuilds the cards when the states changed from outside (loading, undo, another action).</summary>
    private void SyncStateItems()
    {
        string source = IsMultiStateAction ? ActionParameter ?? "" : "";
        if (source == _multiStateSource) return;

        _multiStateSource = source;
        _multiState = MultiStateModel.Parse(source);
        RebuildStateItems();
    }

    private void RebuildStateItems()
    {
        StateItems.Clear();
        for (int i = 0; i < _multiState.States.Count; i++) StateItems.Add(new StateStepItemViewModel(_multiState.States[i], i + 1, SaveStates));
        MarkCurrentState();
        OnPropertyChanged(nameof(CanAddState));
        OnPropertyChanged(nameof(CanRemoveState));
    }

    private void MarkCurrentState()
    {
        for (int i = 0; i < StateItems.Count; i++) StateItems[i].IsCurrent = i == _stateIndex % StateItems.Count;
    }

    private void SaveStates()
    {
        _multiStateSource = _multiState.ToParameterString();   // our own write: the cards stay, so typing is not interrupted
        ActionParameter = _multiStateSource;
    }

    [RelayCommand]
    private void AddState()
    {
        if (!CanAddState) return;
        _multiState.States.Add(new KeyStateStep());
        RebuildStateItems();
        SaveStates();
    }

    [RelayCommand]
    private void RemoveState(StateStepItemViewModel? item)
    {
        if (item == null || !CanRemoveState || !_multiState.States.Remove(item.Step)) return;
        EditingStateSlot = null;
        RebuildStateItems();
        SaveStates();
    }

    [RelayCommand]
    private void MoveStateUp(StateStepItemViewModel? item)
    {
        int at = item == null ? -1 : _multiState.States.IndexOf(item.Step);
        if (at < 1) return;
        (_multiState.States[at - 1], _multiState.States[at]) = (_multiState.States[at], _multiState.States[at - 1]);
        EditingStateSlot = null;
        RebuildStateItems();
        SaveStates();
    }

    [RelayCommand]
    private void ShowState(StateStepItemViewModel? item)
    {
        if (item != null) ShowStateRequested?.Invoke(this, item.Number - 1);
    }

    /// <summary>Puts <paramref name="action"/> into a state. False when a state cannot run it.</summary>
    public bool AssignStateAction(int slot, DeckActionType action)
    {
        SyncStateItems();
        if (slot < 0 || slot >= StateItems.Count) return false;
        if (action != DeckActionType.None && !MultiStateModel.CanBeStateAction(action)) return false;

        StateItems[slot].SetAction(action, action == DeckActionType.None ? "" : GetDefaultActionParameter(action));
        return true;
    }
}
