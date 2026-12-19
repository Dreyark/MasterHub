using System;
using MasterHub.Core.Looks;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// "When" rules of the knobs' LED rings and of the dial (T-12). They ride on the same timer and signals as the key looks, so they cost
/// nothing when no control has a rule. While a condition holds the ring (or the dial) shows the rule's colour; when it stops, the control's own
/// colour comes back. Nothing is lit until the user adds a rule: a deck with no profile stays dark.
/// </summary>
public partial class CanvasViewModel
{
    /// <summary>What the rules of all knobs and of the dial need to be fed with.</summary>
    private LookDemandResult CollectControlLookDemand()
    {
        var demand = LookDemandResult.None;
        foreach (var knob in Knobs) demand = demand.Merge(LookDemand.For(knob.Looks.Rules));
        if (Dial != null) demand = demand.Merge(LookDemand.For(Dial.Looks.Rules));
        return demand;
    }

    /// <summary>One pass over the knobs and the dial: re-evaluates their rules and sends a colour only when what holds has changed.</summary>
    internal void EvaluateControlLooks(ILookSignals signals)
    {
        foreach (var knob in Knobs)
        {
            if (ApplyControlLook(knob.Looks, signals)) PushKnobLed(knob);
        }

        if (Dial != null && ApplyControlLook(Dial.Looks, signals)) PushDialColor(Dial);
    }

    private static bool ApplyControlLook(ControlLooks looks, ILookSignals signals)
    {
        if (!looks.HasRules && looks.AppliedSignature.Length == 0) return false;

        var look = KeyLookEvaluator.Evaluate(looks.Rules, signals, looks.State);
        if (look.Signature == looks.AppliedSignature) return false;

        looks.AppliedSignature = look.Signature;
        looks.AppliedColor = look.Background;
        return true;
    }

    /// <summary>
    /// Shows a knob's ring: the colour of the rules that hold (in the knob's brightness, or full when it is 0 – a rule is a request to light up),
    /// otherwise the knob's own colour, brightness and mode. Also what the deck gets when it connects or wakes up.
    /// </summary>
    internal void PushKnobLed(KnobItemViewModel knob)
    {
        bool ruled = knob.Looks.AppliedColor != null;
        string hex = knob.Looks.AppliedColor ?? knob.ColorHex;
        byte brightness = KnobLedBrightness(knob, ruled);

        if (global::Avalonia.Media.Color.TryParse(hex, out var col))
        {
            var (r, g, b) = ColorStudioHelper.CalibrateForHardwareLed(col.R, col.G, col.B, brightness);
            _deviceService.SetKnobLedColor(knob.Index, r, g, b);
        }
        _deviceService.SetKnobLedMode(knob.Index, ruled ? KnobLedMode.Static : knob.LedMode);   // a colour rule is a still colour
        _deviceService.SetKnobLedBrightness(knob.Index, brightness);
    }

    /// <summary>The colour of the dial: a rule's, or its own. A dial that shows a picture keeps it (a rule is about colour).</summary>
    internal void PushDialColor(DialItemViewModel dial)
    {
        if (!string.IsNullOrEmpty(dial.ImagePath) && System.IO.File.Exists(dial.ImagePath)) return;

        if (global::Avalonia.Media.Color.TryParse(dial.Looks.AppliedColor ?? dial.ColorHex, out var col))
            _deviceService.SetDialColor(col.R, col.G, col.B);
    }

    private void OnKnobLooksChanged(KnobItemViewModel knob)
    {
        UpdateMonitoringDemand();   // a rule may need the monitor, the player or the clock (or no longer needs them)
        PushKnobLed(knob);          // back to the ring's own colour until the next pass says a rule holds
        ScheduleAutoSave();
    }

    private void OnDialLooksChanged(DialItemViewModel dial)
    {
        UpdateMonitoringDemand();
        PushDialColor(dial);
        ScheduleAutoSave();
    }
}
