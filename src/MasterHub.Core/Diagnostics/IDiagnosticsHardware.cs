using System;
using System.Collections.Generic;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

/// <summary>One module as the diagnostics page sees it. <paramref name="SilentName"/>: its name when it is plugged in but does not answer.</summary>
public sealed record ModuleStatus(MasterHubModuleType Module, bool Connected, string Serial, string? SilentName = null);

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
/// sends only colours and pictures, and the reads are only the two the app already makes (fader positions, base orientation).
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

    /// <summary>
    /// Shows a picture on the held keys exactly as it is, without turning it for a deck that stands upright: on the whole panel
    /// (<paramref name="key"/> -1) or on one key, counted on the module itself. 0 = accepted.
    /// </summary>
    /// <param name="overlap">Sends this one picture the fast or the plain way; <c>null</c> = as <see cref="OverlapPictures"/> says.</param>
    int ShowTestPicture(int key, byte[] jpeg, bool? overlap = null);

    /// <summary>Whether pictures are sent with several of their parts on their way at once (P-07).</summary>
    bool OverlapPictures { get; set; }

    /// <summary>How long one search for modules takes (it runs every two seconds, P-08).</summary>
    TimeSpan MeasureModuleSearch();

    IReadOnlyList<ModuleRead> ReadModule(MasterHubModuleType module);

    DeckCounters Counters { get; }

    event Action<MasterHubModuleType, HardwareFaultKind, string>? HardwareFault;
}
