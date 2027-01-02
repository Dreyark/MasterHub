using System;
using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// Key presses and releases of the deck. A release belongs to what the key was when it went <b>down</b>: the page or the profile may
/// have changed since, and a push-to-talk key whose release went to another key would leave the microphone open.
/// </summary>
public partial class CanvasViewModel
{
    /// <summary>What the press of a key started, and what therefore has to end with it.</summary>
    private sealed class HeldKey
    {
        /// <summary>Ends what lasts as long as the press (push-to-talk, a key of a plugin). Always runs.</summary>
        public Action? LetGo { get; set; }

        /// <summary>Tells the key engine about the release. Not run when the key's place was taken by another key.</summary>
        public Action? EngineRelease { get; set; }
    }

    private readonly Dictionary<int, HeldKey> _heldKeys = new();

    private void OnKeyStateChanged(int keyIndex, bool isPressed)
    {
        if (keyIndex < 0 || keyIndex >= Keys.Count) return;

        var key = Keys[keyIndex];
        key.IsPressed = isPressed;
        if (isPressed) FlashPressedKey(key);

        if (key.HasActiveImage || !string.IsNullOrWhiteSpace(key.ActiveCustomTitle) || !string.IsNullOrWhiteSpace(key.ActiveBackgroundColorHex) || key.IsActiveToggleState)
        {
            RenderKeyVisual(key, sendToHardware: true);
        }

        if (isPressed && IsSceneActive) _panorama?.Press(keyIndex);   // T-23: a ring over the scene
        OnHoldConfirmKey(key, isPressed);   // T-03: bar on a power key while it is held

        bool wasHeld = _heldKeys.Remove(keyIndex, out var held);
        if (wasHeld) held!.LetGo?.Invoke();
        if (isPressed) PressKey(key);
        else held?.EngineRelease?.Invoke();   // nothing for a key that was let go when its page went away
    }

    private void PressKey(KeyItemViewModel key)
    {
        var held = new HeldKey();
        _heldKeys[key.Index] = held;   // before anything runs: the action of the key may load another page
        int index = key.Index;

        if (key.AssignedAction == DeckActionType.DiscordPushToTalk && !BlockedByDryRun(key))
        {
            held.LetGo = () => _ = _discordService.SetPushToTalkActiveAsync(false);
            _ = _discordService.SetPushToTalkActiveAsync(true);
        }

        // T-17 f: push-to-talk / push-to-mute
        if (key.IsMuteAction && key.MutePressMode != MutePressMode.Toggle)
        {
            if (BlockedByDryRun(key)) return;
            var (action, parameter, mode) = (key.AssignedAction, key.ActionParameter, key.MutePressMode);
            held.LetGo = () => SetMuteWhileHeld(index, action, parameter, mode, pressed: false);
            if (HandleMutePress(key, pressed: true)) return;
            held.LetGo = null;
        }

        var bound = key.GestureBindings;   // the user's own Hold / Double and the built-in ones of a timer key
        if (IsHeldByPlugin(key) && !bound.Any && key.PressMode == KeyPressMode.OnPress)
        {
            CountPress(key);
            if (!BlockedByDryRun(key)) held.LetGo = PressPluginKey(key);
            return;   // the plugin gets this one press and its release, not a second one from the key engine
        }

        if (bound.Any)
        {
            // Press + Hold and/or Double on one key: the engine tells them apart (the tap waits for the release).
            held.EngineRelease = () => _keyInteractionEngine.HandleGestureEvent(index, false, bound);
            _keyInteractionEngine.HandleGestureEvent(index, true, bound);
            return;
        }

        var (engineMode, holdMs) = PowerActionGuard.Resolve(key.AssignedAction, key.PressMode, key.SkipPowerConfirmation);
        held.EngineRelease = () => _keyInteractionEngine.HandleKeyEvent(index, false, engineMode, holdMs);
        _keyInteractionEngine.HandleKeyEvent(index, true, engineMode, holdMs);
    }

    private bool IsHeldByPlugin(KeyItemViewModel key) =>
        _streamDeckPluginHost != null && key.AssignedAction == DeckActionType.StreamDeckPluginAction && !string.IsNullOrEmpty(key.StreamDeckPluginUuid);

    /// <summary>Sends the key-down to the plugin and returns what sends the matching key-up.</summary>
    private Action PressPluginKey(KeyItemViewModel key)
    {
        var host = _streamDeckPluginHost!;
        var (index, plugin, action, settings) = (key.Index, key.StreamDeckPluginUuid, key.StreamDeckActionUuid, key.StreamDeckSettingsJson);
        _ = host.SendKeyDownAsync(index, plugin, action, settings);
        return () => _ = host.SendKeyUpAsync(index, plugin, action, settings);
    }

    /// <summary>
    /// The keys on the deck are about to become other keys: whatever is held is let go now, and the key engine forgets all of them, so
    /// neither a late release nor a pending hold or double tap runs the action that takes the place.
    /// </summary>
    private void ReleaseHeldKeys()
    {
        var held = _heldKeys.Values.ToList();
        _heldKeys.Clear();
        foreach (var key in held) key.LetGo?.Invoke();

        for (int i = 0; i < Keys.Count; i++) _keyInteractionEngine.Forget(i);
        _holdProgress.Clear();
        _holdProgressTimer?.Stop();
    }

    /// <summary>The same for the clicks of the knobs and the dial, which belong to the profile, not to a page.</summary>
    private void ForgetControlClicks()
    {
        for (int i = 0; i < Knobs.Count; i++) _keyInteractionEngine.Forget(KnobGestureBase + i);
        _keyInteractionEngine.Forget(DialGestureId);
    }
}
