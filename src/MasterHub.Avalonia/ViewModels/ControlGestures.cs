using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>
/// Hold and double-press of a push button that is not a key – a knob's click or the dial's click (T-05). The tap stays the control's own
/// <c>PressAction</c>; this holds the two extra bindings, the same <see cref="KeyGestures"/> a key saves. A control without any binding
/// behaves exactly as before (the tap fires on the way down).
/// </summary>
public sealed partial class ControlGestures : ObservableObject
{
    private DeckActionType _holdAction;
    private string _holdParameter = "";
    private DeckActionType _doubleAction;
    private string _doubleParameter = "";

    /// <summary>Called when a binding changed (the canvas saves the profile).</summary>
    public Action? Changed { get; set; }

    public static IReadOnlyList<GestureActionOption> Options => KeyItemViewModel.GestureActionOptions;

    public DeckActionType HoldAction
    {
        get => _holdAction;
        set
        {
            if (!SetProperty(ref _holdAction, value)) return;
            OnPropertyChanged(nameof(SelectedHoldOption));
            Notify();
        }
    }

    public string HoldParameter
    {
        get => _holdParameter;
        set { if (SetProperty(ref _holdParameter, value ?? "")) Changed?.Invoke(); }
    }

    public DeckActionType DoubleAction
    {
        get => _doubleAction;
        set
        {
            if (!SetProperty(ref _doubleAction, value)) return;
            OnPropertyChanged(nameof(SelectedDoubleOption));
            Notify();
        }
    }

    public string DoubleParameter
    {
        get => _doubleParameter;
        set { if (SetProperty(ref _doubleParameter, value ?? "")) Changed?.Invoke(); }
    }

    public GestureActionOption SelectedHoldOption
    {
        get => Options.FirstOrDefault(o => o.Action == HoldAction) ?? Options[0];
        set => HoldAction = value?.Action ?? DeckActionType.None;
    }

    public GestureActionOption SelectedDoubleOption
    {
        get => Options.FirstOrDefault(o => o.Action == DoubleAction) ?? Options[0];
        set => DoubleAction = value?.Action ?? DeckActionType.None;
    }

    public bool HasHold => HoldAction != DeckActionType.None;
    public bool HasDouble => DoubleAction != DeckActionType.None;
    public bool HasAny => HasHold || HasDouble;

    /// <summary>What the engine has to know: which gestures exist, and a longer hold for a Hold that shuts the PC down (as on a hardware power key).</summary>
    public GestureBindings Bindings =>
        new(HasHold, HasDouble, HasHold && PowerActionGuard.IsDestructive(HoldAction) ? PowerActionGuard.HoldToConfirmMs : null);

    /// <summary>The model to save, or <c>null</c> when there is no extra gesture (so an old-style control stays old-style).</summary>
    public KeyGestures? ToModel() => !HasAny ? null : new KeyGestures
    {
        Hold = HasHold ? new KeyGestureBinding { Action = HoldAction, ActionParameter = HoldParameter } : null,
        Double = HasDouble ? new KeyGestureBinding { Action = DoubleAction, ActionParameter = DoubleParameter } : null
    };

    public void Load(KeyGestures? model)
    {
        _holdAction = model?.Hold?.Action ?? DeckActionType.None;
        _holdParameter = model?.Hold?.ActionParameter ?? "";
        _doubleAction = model?.Double?.Action ?? DeckActionType.None;
        _doubleParameter = model?.Double?.ActionParameter ?? "";
        OnPropertyChanged(string.Empty);   // everything shown here may have changed; loading is not an edit, so nothing is saved
    }

    private void Notify()
    {
        OnPropertyChanged(nameof(HasHold));
        OnPropertyChanged(nameof(HasDouble));
        OnPropertyChanged(nameof(HasAny));
        Changed?.Invoke();
    }
}
