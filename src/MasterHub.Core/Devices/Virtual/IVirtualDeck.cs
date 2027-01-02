using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Models;

namespace MasterHub.Core.Devices.Virtual;

/// <summary>What can be pressed on the deck.</summary>
public enum VirtualButton { Key, Knob, Dial }

/// <summary>What can be turned on the deck.</summary>
public enum VirtualWheel { Knob, Roller, Dial }

/// <summary>One module of the virtual deck.</summary>
/// <param name="Attached">It lies on the base.</param>
/// <param name="Connected">The app has it open.</param>
/// <param name="Backlight">Backlight of its screen in percent; <c>null</c> without a screen.</param>
/// <param name="Lights">Its lights; empty when it has none.</param>
public sealed record VirtualModuleState(string Name, MasterHubModuleType Type, bool Attached, bool Connected, bool SoftwareMode, int? Backlight,
    int Pictures, int BrokenPictures, IReadOnlyList<VirtualLight> Lights);

/// <summary>The deck of the test copy, seen from the side of the person who sits in front of it.</summary>
public interface IVirtualDeck
{
    IReadOnlyList<VirtualModuleState> Modules { get; }
    IReadOnlyList<int> Faders { get; }
    bool IsUpright { get; }

    /// <summary>Presses, waits and lets go. <paramref name="index"/> counts from 0, the keys as they lie in front of the person now.</summary>
    /// <returns><c>false</c> when the module is not connected.</returns>
    Task<bool> PressAsync(VirtualButton button, int index, TimeSpan hold, CancellationToken ct = default);

    /// <summary>Turns step by step: right or up when <paramref name="steps"/> is positive.</summary>
    /// <param name="pause">Time between two steps. Short pauses make the app count more for each step, as on a real deck.</param>
    Task<bool> TurnAsync(VirtualWheel wheel, int index, int steps, TimeSpan pause, CancellationToken ct = default);

    /// <summary>Moves a fader to 0–100.</summary>
    bool Slide(int fader, int percent);

    /// <summary>Takes a module off the base or puts it back; returns when the app has noticed.</summary>
    void Attach(MasterHubModuleType module, bool attached);

    /// <summary>Lays the deck flat or stands it upright.</summary>
    bool Tilt(bool upright);

    /// <summary>A PNG of the keys and the dial as they look now; <c>null</c> when neither is attached.</summary>
    byte[]? Picture();
}
