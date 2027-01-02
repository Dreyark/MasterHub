using MasterHub.Core.Actions;

namespace MasterHub.Avalonia.ViewModels.Canvas;

public partial class CanvasViewModel
{
    /// <summary>Applies the user's gesture timing (Settings) to the key engine: Hold time and the Double-tap window.</summary>
    public void ApplyGestureTimes(int holdMs, int doubleMs)
    {
        _keyInteractionEngine.HoldDurationMs = System.Math.Clamp(holdMs, 200, 3000);
        _keyInteractionEngine.DoublePressIntervalMs = System.Math.Clamp(doubleMs, 100, 1000);
    }

    private void OnGestureTriggered(int keyIndex, KeyGesture gesture)
    {
        if (global::Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            RunGesture(keyIndex, gesture);
        }
        else
        {
            int view = _pageRenderVersion;   // a page that came up meanwhile has another key there
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (view == _pageRenderVersion || keyIndex >= KnobGestureBase) RunGesture(keyIndex, gesture); });
        }
    }

    /// <summary>Runs what a recognised gesture of a key does: the tap is the key's own action, Hold and Double are its extra bindings.</summary>
    internal void RunGesture(int keyIndex, KeyGesture gesture)
    {
        if (keyIndex >= KnobGestureBase)
        {
            RunControlGesture(keyIndex, gesture);   // a knob's or the dial's click, not a key
            return;
        }
        if (keyIndex < 0 || keyIndex >= Keys.Count) return;
        var key = Keys[keyIndex];
        CountPress(key);   // T-37: counted only when the user turned counting on
        EndHoldProgress(key);   // T-03: a recognised gesture ends the hold bar

        switch (gesture)
        {
            case KeyGesture.Press:
                ExecuteKeyAction(key);
                break;
            case KeyGesture.Hold:
                if (TryRunBuiltInTimerGesture(key, gesture)) break;
                ExecuteGestureBinding(key, key.HoldAction, key.HoldParameter, confirmedByHold: true);
                break;
            case KeyGesture.Double:
                if (TryRunBuiltInTimerGesture(key, gesture)) break;
                ExecuteGestureBinding(key, key.DoubleAction, key.DoubleParameter, confirmedByHold: false);
                break;
        }
    }

    /// <summary>
    /// Runs a Hold / Double binding through the normal action dispatcher by wrapping it in a throw-away key (the same
    /// technique as conditional actions). A destructive Hold was held for <c>PowerActionGuard.HoldToConfirmMs</c> (the
    /// engine was told so), which already is the confirmation; a destructive Double still asks.
    /// </summary>
    /// <param name="alwaysAsk">A power action asks even on a key that opted out of the hold.</param>
    private void ExecuteGestureBinding(KeyItemViewModel key, DeckActionType action, string parameter, bool confirmedByHold, bool alwaysAsk = false)
    {
        if (action == DeckActionType.None) return;

        using var temp = new KeyItemViewModel
        {
            Index = key.Index,
            AssignedAction = action,
            ActionParameter = parameter,
            SkipPowerConfirmation = key.SkipPowerConfirmation && !alwaysAsk,
            IsActiveToggleState = key.IsActiveToggleState
        };

        if (confirmedByHold && PowerActionGuard.IsDestructive(action) && !key.SkipPowerConfirmation) _holdConfirmedKey = temp;
        try
        {
            ExecuteKeyAction(temp);
        }
        finally
        {
            _holdConfirmedKey = null;
        }

        if (temp.IsActiveToggleState != key.IsActiveToggleState)
        {
            key.IsActiveToggleState = temp.IsActiveToggleState;
            RenderKeyVisual(key, sendToHardware: true);
        }
    }

    // ── knob and dial clicks (T-05) ───────────────────────────────────────────────────────────
    // The gesture engine tells controls apart by a number. Keys use 0..14, so a knob is 100 + its index and the dial is 200.

    internal const int KnobGestureBase = 100;
    internal const int DialGestureId = 200;

    /// <summary>Runs what a recognised gesture of a knob's or the dial's click does: the tap is its own action, Hold and Double are its extra bindings.</summary>
    internal void RunControlGesture(int controlId, KeyGesture gesture)
    {
        ControlGestures? extra;
        DeckActionType tapAction;
        string tapParameter;

        if (controlId == DialGestureId && Dial != null)
        {
            extra = Dial.Gestures;
            tapAction = Dial.PressAction;
            tapParameter = Dial.PressActionParameter;
        }
        else if (controlId >= KnobGestureBase && controlId - KnobGestureBase < Knobs.Count)
        {
            var knob = Knobs[controlId - KnobGestureBase];
            extra = knob.Gestures;
            tapAction = knob.PressAction;
            tapParameter = knob.PressActionParameter;
        }
        else
        {
            return;
        }

        switch (gesture)
        {
            case KeyGesture.Press:
                RunControlBinding(tapAction, tapParameter, confirmedByHold: false);
                break;
            case KeyGesture.Hold:
                RunControlBinding(extra.HoldAction, extra.HoldParameter, confirmedByHold: true);
                break;
            case KeyGesture.Double:
                RunControlBinding(extra.DoubleAction, extra.DoubleParameter, confirmedByHold: false);
                break;
        }
    }

    /// <summary>Runs an action through the normal dispatcher on the shared virtual key. A destructive Hold was held for the confirmation time, so it needs no second question.</summary>
    private void RunControlBinding(DeckActionType action, string parameter, bool confirmedByHold)
    {
        if (action == DeckActionType.None) return;

        _virtualActionKey.AssignedAction = action;
        _virtualActionKey.ActionParameter = parameter;
        if (confirmedByHold && PowerActionGuard.IsDestructive(action)) _holdConfirmedKey = _virtualActionKey;
        try
        {
            ExecuteKeyAction(_virtualActionKey);
        }
        finally
        {
            _holdConfirmedKey = null;
        }
    }
}
