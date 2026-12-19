using System;
using System.Collections.Generic;
using MasterHub.Core.Actions;
using MasterHub.Core.Devices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The "Lighting effect" action (T-18): a key (alone, in a multi-action or as one side of a toggle) puts the base's edge light, the
/// faders or the knobs in an effect, or gives them back to the profile. Like the lights of the CLI it is "for now": nothing is saved in a
/// profile, and it lasts until the key says <c>profile</c>, another profile is applied, or the deck wakes up and gets its profile again.
/// </summary>
public partial class CanvasViewModel
{
    /// <summary>The targets a key has put in an effect (they keep what the key set until it gives them back).</summary>
    private readonly HashSet<LightingTarget> _lightingTargets = new();

    internal IReadOnlyCollection<LightingTarget> LightingTargetsInEffect => _lightingTargets;

    private bool TryExecuteLightingAction(KeyItemViewModel key)
    {
        if (key.AssignedAction != DeckActionType.LightingEffect) return false;

        var command = LightingAction.Parse(key.ActionParameter);
        if (command != null) ApplyLighting(command);   // a parameter that is not understood does nothing (the editor and the API say why)
        return true;
    }

    /// <summary>Does what a lighting key says on its target (all = the base, the faders and the knobs).</summary>
    internal void ApplyLighting(LightingCommand command)
    {
        var targets = command.Target == LightingTarget.All
            ? new[] { LightingTarget.Base, LightingTarget.Faders, LightingTarget.Knobs }
            : new[] { command.Target };

        foreach (var target in targets)
        {
            if (command.IsRevert) GiveBackToProfile(target);
            else ShowEffect(target, command);
        }
    }

    /// <summary>The effect, from the colour the key names (white when the effect needs one and the key names none, so it is never invisible on a dark deck).</summary>
    private void ShowEffect(LightingTarget target, LightingCommand command)
    {
        _lightingTargets.Add(target);
        var effect = command.Effect!.Value;

        string? colour = command.ColorHex ?? (LightingAction.NeedsColor(effect) ? "#FFFFFF" : null);
        bool sendsColour = effect != LedEffect.Disable && colour != null;

        switch (target)
        {
            case LightingTarget.Base:
                if (sendsColour) SendBaseColour(colour!, BaseStation.Brightness);
                _deviceService.SetBaseLedMode(effect);   // after the colour: a colour puts the module back in static mode
                break;

            case LightingTarget.Faders:
                foreach (var slider in Sliders)
                {
                    if (sendsColour) SendColour(colour!, Lit(slider.Brightness), (r, g, b) => _deviceService.SetSliderLedColor(slider.Index, r, g, b));
                    _deviceService.SetSliderLedMode(slider.Index, effect);
                }
                break;

            case LightingTarget.Knobs:
                foreach (var knob in Knobs)
                {
                    byte brightness = Lit(knob.Brightness);
                    if (sendsColour) SendColour(colour!, brightness, (r, g, b) => _deviceService.SetKnobLedColor(knob.Index, r, g, b));
                    _deviceService.SetKnobLedMode(knob.Index, (KnobLedMode)(byte)effect);
                    _deviceService.SetKnobLedBrightness(knob.Index, brightness);
                }
                break;
        }

        if (command.Speed is int speed) _deviceService.SetLedSpeed((byte)speed);
    }

    /// <summary>The profile's own lights again for one target.</summary>
    private void GiveBackToProfile(LightingTarget target)
    {
        _lightingTargets.Remove(target);

        switch (target)
        {
            case LightingTarget.Base:
                ApplyBaseEdge();
                break;
            case LightingTarget.Faders:
                foreach (var slider in Sliders) PushSliderLed(slider);
                break;
            case LightingTarget.Knobs:
                foreach (var knob in Knobs) PushKnobLed(knob);
                break;
        }
    }

    /// <summary>An effect is a request to light up: a brightness of 0 (the dark default) would hide it, so full brightness is used then.</summary>
    private static byte Lit(byte brightness) => brightness > 0 ? brightness : (byte)100;

    private void SendBaseColour(string hex, byte brightness) =>
        SendColour(hex, Lit(brightness), (r, g, b) => _deviceService.SetBaseLedColor(r, g, b));

    private static void SendColour(string hex, byte brightness, Action<byte, byte, byte> send)
    {
        if (!global::Avalonia.Media.Color.TryParse(hex, out var col)) return;
        var (r, g, b) = ColorStudioHelper.CalibrateForHardwareLed(col.R, col.G, col.B, brightness);
        send(r, g, b);
    }
}
