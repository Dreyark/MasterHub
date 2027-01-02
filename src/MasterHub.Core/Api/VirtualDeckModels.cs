using System.Collections.Generic;

namespace MasterHub.Core.Api;

/// <summary><c>POST /api/virtual/press</c>.</summary>
public sealed class VirtualPressRequest
{
    /// <summary><c>keys.0</c>–<c>keys.14</c>, <c>knobs.0</c>–<c>knobs.2</c> or <c>dial</c>.</summary>
    public string? Control { get; set; }

    /// <summary>How long it is held, in milliseconds (default 80).</summary>
    public int? Ms { get; set; }
}

/// <summary><c>POST /api/virtual/turn</c>.</summary>
public sealed class VirtualTurnRequest
{
    /// <summary><c>knobs.0</c>–<c>knobs.2</c>, <c>rollers.0</c> (left), <c>rollers.1</c> or <c>dial</c>.</summary>
    public string? Control { get; set; }

    /// <summary>Steps to the right (or up); negative to the left (or down).</summary>
    public int? Steps { get; set; }

    /// <summary>Turns quickly: the app then counts up to three for each step.</summary>
    public bool Fast { get; set; }
}

/// <summary><c>POST /api/virtual/slide</c>: a fader (<c>faders.0</c>–<c>faders.4</c>) to 0–100.</summary>
public sealed class VirtualSlideRequest
{
    public string? Control { get; set; }
    public int? Value { get; set; }
}

/// <summary><c>POST /api/virtual/attach</c>: takes a module off (<c>attached: false</c>) or puts it back.</summary>
public sealed class VirtualAttachRequest
{
    /// <summary><c>keys</c>, <c>knobs</c>, <c>faders</c>, <c>rollers</c>, <c>dial</c> or <c>base</c>.</summary>
    public string? Module { get; set; }
    public bool? Attached { get; set; }
}

/// <summary><c>POST /api/virtual/tilt</c>: stands the deck upright or lays it flat.</summary>
public sealed class VirtualTiltRequest
{
    public bool? Upright { get; set; }
}

/// <param name="Lights">What each light shows: <c>#rrggbb 80%</c>, an effect by name, or <c>off</c>.</param>
public sealed record VirtualModuleInfo(string Name, bool Attached, bool Connected, int? Backlight, int Pictures, int BrokenPictures, List<string> Lights);

/// <summary>Answer of <c>GET /api/virtual</c>.</summary>
public sealed record VirtualDeckInfo(List<VirtualModuleInfo> Modules, List<int> Faders, bool Upright, bool Asleep, bool Paused);

/// <summary>Answer of <c>GET /api/virtual/screen</c>: a PNG (base64) of the keys and the dial.</summary>
public sealed record VirtualScreen(string Format, string Data);

/// <summary>Answer of the routes that do something to the virtual deck.</summary>
/// <param name="Asleep">The deck sleeps or is paused, so the app does not listen to it.</param>
public sealed record VirtualDone(string Done, bool Asleep);
