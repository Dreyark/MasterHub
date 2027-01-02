using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Devices;
using MasterHub.Core.Devices.Virtual;
using MasterHub.Core.Models;

namespace MasterHub.Core.Api;

/// <summary>
/// <c>/api/virtual</c>: the hands of the person in front of the virtual deck. The routes exist only in the test copy: nobody can press a key of
/// a real deck from outside, and an assistant cannot press one here either, because a key does on this PC what it is set to do.
/// </summary>
public sealed partial class LocalApiServer
{
    private const int MaxHoldMs = 5000, MaxSteps = 40;

    /// <summary>The app counts a step more than once when the last one was less than 110 ms ago.</summary>
    private static readonly TimeSpan SlowStep = TimeSpan.FromMilliseconds(120), FastStep = TimeSpan.FromMilliseconds(20);

    /// <summary>The virtual deck of the test copy; <c>null</c> in the app in use.</summary>
    public IVirtualDeck? VirtualDeck { get; set; }

    private async Task<(int Status, object? Payload)> RouteVirtualAsync(string method, string[] seg, string? body, AssistantLimits? assistant, CancellationToken ct)
    {
        if (VirtualDeck is not { } deck) return (404, new { error = "only the test copy has a virtual deck (start the app with " + TestCopy.Argument + ")" });

        string route = seg.Length switch { 2 => "", 3 => seg[2], _ => "?" };
        if (route is "" or "screen")
        {
            if (method != "GET") return (405, new { error = "method not allowed" });
            if (route == "") return (200, Describe(deck));
            return deck.Picture() is { } png
                ? (200, new VirtualScreen("png", Convert.ToBase64String(png)))
                : (409, new { error = "neither the keys nor the dial are on the deck" });
        }

        if (route is not ("press" or "turn" or "slide" or "attach" or "tilt")) return (404, new { error = "not found" });
        if (method != "POST") return (405, new { error = "method not allowed" });
        if (assistant != null) return (403, new { error = "an assistant cannot press or turn anything on the deck" });
        return route switch
        {
            "press" => await PressAsync(deck, body, ct).ConfigureAwait(false),
            "turn" => await TurnAsync(deck, body, ct).ConfigureAwait(false),
            "slide" => Slide(deck, body),
            "attach" => Attach(deck, body),
            _ => Tilt(deck, body)
        };
    }

    private async Task<(int, object?)> PressAsync(IVirtualDeck deck, string? body, CancellationToken ct)
    {
        if (!TryRead<VirtualPressRequest>(body, out var request, out var bad)) return bad;
        var errors = new List<string>();
        var target = ButtonOf(request.Control);
        if (target == null) errors.Add($"control: '{request.Control}' cannot be pressed (keys.0–keys.{ProfileValidator.KeyCount - 1}, knobs.0–knobs.2, dial)");
        int ms = request.Ms ?? 80;
        if (ms is < 10 or > MaxHoldMs) errors.Add($"ms must be 10–{MaxHoldMs}");
        if (errors.Count > 0) return Invalid(errors);

        bool done = await deck.PressAsync(target!.Value.Button, target.Value.Index, TimeSpan.FromMilliseconds(ms), ct).ConfigureAwait(false);
        return Answer(done, request.Control!);
    }

    private static (VirtualButton Button, int Index)? ButtonOf(string? control)
    {
        if (ProfileValidator.ParseKeyIndex(control ?? "") is { } key) return (VirtualButton.Key, key);
        return ProfileValidator.ParseOtherControl(control) switch
        {
            { Kind: ControlKind.Knob, Part: ControlPart.Main } knob => (VirtualButton.Knob, knob.Index),
            { Kind: ControlKind.Dial, Part: ControlPart.Main } => (VirtualButton.Dial, 0),
            _ => null
        };
    }

    private async Task<(int, object?)> TurnAsync(IVirtualDeck deck, string? body, CancellationToken ct)
    {
        if (!TryRead<VirtualTurnRequest>(body, out var request, out var bad)) return bad;
        var errors = new List<string>();
        (VirtualWheel Wheel, int Index)? target = ProfileValidator.ParseOtherControl(request.Control) switch
        {
            { Kind: ControlKind.Knob, Part: ControlPart.Main } knob => (VirtualWheel.Knob, knob.Index),
            { Kind: ControlKind.Roller } roller => (VirtualWheel.Roller, roller.Index),
            { Kind: ControlKind.Dial, Part: ControlPart.Main } => (VirtualWheel.Dial, 0),
            _ => null
        };
        if (target == null) errors.Add($"control: '{request.Control}' cannot be turned (knobs.0–knobs.2, rollers.0, rollers.1, dial)");
        int steps = request.Steps ?? 0;
        if (steps is 0 or < -MaxSteps or > MaxSteps) errors.Add($"steps must be 1–{MaxSteps} to the right or -1 to -{MaxSteps} to the left");
        if (errors.Count > 0) return Invalid(errors);

        bool done = await deck.TurnAsync(target!.Value.Wheel, target.Value.Index, steps, request.Fast ? FastStep : SlowStep, ct).ConfigureAwait(false);
        return Answer(done, request.Control!);
    }

    private (int, object?) Slide(IVirtualDeck deck, string? body)
    {
        if (!TryRead<VirtualSlideRequest>(body, out var request, out var bad)) return bad;
        var errors = new List<string>();
        var fader = ProfileValidator.ParseOtherControl(request.Control);
        if (fader is not { Kind: ControlKind.Fader }) errors.Add($"control: '{request.Control}' is not a fader (faders.0–faders.4)");
        if (request.Value is null or < 0 or > 100) errors.Add("value must be 0–100");
        if (errors.Count > 0) return Invalid(errors);
        return Answer(deck.Slide(fader!.Value.Index, request.Value!.Value), request.Control!);
    }

    private (int, object?) Attach(IVirtualDeck deck, string? body)
    {
        if (!TryRead<VirtualAttachRequest>(body, out var request, out var bad)) return bad;
        var errors = new List<string>();
        var module = ModuleNames.FirstOrDefault(n => string.Equals(n.Name, request.Module, StringComparison.OrdinalIgnoreCase));
        if (module.Name == null) errors.Add("module must be one of " + string.Join(", ", ModuleNames.Select(n => n.Name)));
        if (request.Attached == null) errors.Add("attached must be true or false");
        if (errors.Count > 0) return Invalid(errors);
        deck.Attach(module.Type, request.Attached!.Value);
        return Answer(true, module.Name!);
    }

    private (int, object?) Tilt(IVirtualDeck deck, string? body)
    {
        if (!TryRead<VirtualTiltRequest>(body, out var request, out var bad)) return bad;
        if (request.Upright is not { } upright) return Invalid(new List<string> { "upright must be true or false" });
        return Answer(deck.Tilt(upright), upright ? "upright" : "flat");
    }

    private bool DeckIsAsleep => _hardware is { IsStandby: true } or { IsPaused: true };

    private (int, object?) Answer(bool done, string what) => done
        ? (200, new VirtualDone(what, DeckIsAsleep))
        : (409, new { error = $"the module of '{what}' is not connected" });

    private static readonly (string? Name, MasterHubModuleType Type)[] ModuleNames =
    [
        ("keys", MasterHubModuleType.KeyDeck15), ("knobs", MasterHubModuleType.Knob3), ("faders", MasterHubModuleType.Fader5),
        ("rollers", MasterHubModuleType.RollerDial), ("dial", MasterHubModuleType.DialDisplay), ("base", MasterHubModuleType.BaseStation)
    ];

    private VirtualDeckInfo Describe(IVirtualDeck deck) => new(
        deck.Modules.Select(m => new VirtualModuleInfo(ModuleNames.First(n => n.Type == m.Type).Name!, m.Attached, m.Connected, m.Backlight,
            m.Pictures, m.BrokenPictures, m.Lights.Select(Describe).ToList())).ToList(),
        deck.Faders.ToList(), deck.IsUpright, _hardware?.IsStandby == true, _hardware?.IsPaused == true);

    private static string Describe(VirtualLight light) =>
        !light.IsLit ? "off"
        : light.Mode == (byte)LedEffect.Static ? $"#{light.R:x2}{light.G:x2}{light.B:x2} {light.Brightness}%"
        : $"{((LedEffect)light.Mode).ToString().ToLowerInvariant()} {light.Brightness}%";
}
