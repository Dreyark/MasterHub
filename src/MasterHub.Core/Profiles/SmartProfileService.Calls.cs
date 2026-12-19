using System;
using System.Collections.Generic;
using System.Threading;
using MasterHub.Core.Audio;

namespace MasterHub.Core.Profiles;

/// <summary>
/// The call profile: while a call app records the microphone, its profile wins over the app rules. Afterwards the deck goes
/// back to what the window in front asks for, or to the last manual pick. Checked every few seconds, only while a call
/// profile is chosen and auto-switching is on.
/// </summary>
public sealed partial class SmartProfileService
{
    private static readonly TimeSpan CallCheckInterval = TimeSpan.FromSeconds(3);

    private readonly Func<IReadOnlyList<string>> _microphoneUsers;
    private Timer? _callTimer;
    private string? _callProfileId;
    private bool _inCall;

    public string? CallProfileId
    {
        get { lock (_syncRoot) { return _callProfileId; } }
        set
        {
            lock (_syncRoot)
            {
                _callProfileId = string.IsNullOrEmpty(value) ? null : value;
                if (_callProfileId == null) _inCall = false;
            }
            RefreshCallWatching();
        }
    }

    private void RefreshCallWatching()
    {
        lock (_syncRoot)
        {
            bool needed = _started && _isEnabled && !_disposed && _callProfileId != null;
            if (!needed)
            {
                _callTimer?.Dispose();
                _callTimer = null;
                _inCall = false;
            }
            else
            {
                _callTimer ??= new Timer(_ => CheckCall(), null, CallCheckInterval, CallCheckInterval);
            }
        }
    }

    /// <summary>One look at who records the microphone; asks for a switch when a call starts or ends.</summary>
    internal void CheckCall()
    {
        bool inCall;
        try { inCall = CallDetector.Detect(_microphoneUsers()) != null; }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SmartProfiles] Call check failed: {ex.Message}");
            return;
        }

        string? target;
        lock (_syncRoot)
        {
            if (!_isEnabled || _disposed || _callProfileId == null || inCall == _inCall) return;
            _inCall = inCall;

            if (inCall)
            {
                target = _callProfileId;
            }
            else
            {
                var rule = FindMatchingRule(_rules, _lastForegroundProcess, _lastForegroundTitle);
                _lastMatchedProfileId = rule?.ProfileId ?? "";
                target = rule?.ProfileId ?? _fallbackProfileId;
            }
        }

        if (!string.IsNullOrEmpty(target)) AutoSwitchProfileRequested?.Invoke(target);
    }
}
