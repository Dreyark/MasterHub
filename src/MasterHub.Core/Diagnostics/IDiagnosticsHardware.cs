using System;
using System.Collections.Generic;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

/// <summary>One module as the diagnostics page sees it.</summary>
public sealed record ModuleStatus(MasterHubModuleType Module, bool Connected, string Serial);

/// <summary>What a module failed to do.</summary>
public enum HardwareFaultKind
{
    PictureFailed = 0,
    LightsFailed = 1
}

/// <summary>One read-only feature report, with how long the module took to answer.</summary>
public sealed record ModuleRead(string Name, bool Ok, string Value, long Milliseconds);

/// <summary>Running totals of what was sent to the deck (for the periodic performance line).</summary>
public readonly record struct DeckCounters(
    long KeyPictures, long KeyPicturesSkipped, long KeyMilliseconds, long DialPictures, long LedSent, long LedSkipped);

/// <summary>
/// What the module test and the diagnostics need from the deck (T-29). Implemented by <c>MasterHubManager</c>. The test
/// sends only colour commands, and the reads are only the two the app already makes (fader positions, base orientation).
/// </summary>
public interface IDiagnosticsHardware
{
    IReadOnlyList<ModuleStatus> ModuleStatuses { get; }

    bool IsStandby { get; }

    /// <summary>
    /// Takes the module for a test, or renews the hold: the app's pictures and lights for it are dropped and its controls do
    /// nothing. The hold ends by itself after <see cref="ModuleHolds.LeaseMs"/> without renewal. <c>false</c> = not connected or in standby.
    /// </summary>
    bool HoldModule(MasterHubModuleType module);

    /// <summary>Gives the module back; the next pictures and lights of the app are sent in full.</summary>
    void ReleaseModule(MasterHubModuleType module);

    bool IsModuleHeld(MasterHubModuleType module);

    /// <summary>Shows a colour on one screen or light of a held module (<paramref name="index"/> -1 = all). 0 = accepted.</summary>
    int ShowTestColour(MasterHubModuleType module, int index, byte r, byte g, byte b);

    IReadOnlyList<ModuleRead> ReadModule(MasterHubModuleType module);

    DeckCounters Counters { get; }

    event Action<MasterHubModuleType, HardwareFaultKind, string>? HardwareFault;
}
