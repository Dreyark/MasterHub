using System;
using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Models;

namespace MasterHub.Core.Devices;

/// <summary>Giving the deck away for a while (T-34 #19) or for good (T-35 #5), and the modules that do not answer (T-34 #13).</summary>
public partial class MasterHubManager
{
    private volatile bool _paused;
    private readonly SilentModules _silent = new();

    public bool IsPaused => _paused;

    /// <summary>The names of the modules that are plugged in but do not answer; taking one off the base and putting it back helps.</summary>
    public IReadOnlyList<string> UnresponsiveModules => _silent.Names;

    /// <summary>When the app closes, the keys and the dial are left to the deck's own animation instead of staying dark.</summary>
    public bool HandBackOnExit { get; set; }

    /// <summary>
    /// Lets go of the whole deck: the lights go out, the keys and the dial return to the deck's own picture, every USB handle is closed.
    /// Nothing is read or drawn, and nothing connects again (not after sleep, not after unlocking) until <see cref="ResumeDeck"/>.
    /// </summary>
    public void PauseDeck()
    {
        lock (_syncLock)
        {
            if (_disposed || _paused) return;
            _paused = true;
            Log("Wstrzymanie decka: moduły oddane, aplikacja nic nie czyta ani nie rysuje.");
            EnterStandby();
            RestoreScreenBrightness();
            DisconnectAll();
            _silent.Clear();
            foreach (var device in ConnectedDevices) device.IsConnected = false;
            DevicesDiscovered?.Invoke(new List<DeviceInfo>(ConnectedDevices));
        }
    }

    /// <summary>Takes the deck back.</summary>
    public void ResumeDeck()
    {
        lock (_syncLock)
        {
            if (_disposed || !_paused) return;
            _paused = false;
            Log("Wznowienie decka.");
            DiscoverAndConnect();
        }
    }

    /// <summary>A sleeping deck is at the lowest backlight; the deck's own picture would hardly be seen in it.</summary>
    private void RestoreScreenBrightness()
    {
        try { if (_hKeypad is { IsValid: true } keypad) keypad.AdjustBacklight(AtLeastMinimum(_keypadBrightness ?? _currentBrightness)); }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { if (_hDial is { IsValid: true } dial) dial.AdjustDialBacklight(AtLeastMinimum(_dialBrightness ?? _currentBrightness)); }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }
}
