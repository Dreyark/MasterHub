namespace MasterHub.Core.Wooting;

/// <summary>
/// Switches the profile of a Wooting keyboard (0 = digital, 1 … 3 = analog) directly over HID. The keyboard is looked for on the first call,
/// and again when it no longer answers. A call waits for the keyboard, so it does not belong on the UI thread.
/// </summary>
public interface IWootingService
{
    /// <summary>Name of the keyboard found last, "" when there was none yet.</summary>
    string ConnectedDeviceName { get; }

    /// <summary>False when there is no keyboard, or it stayed on another profile (the slot is empty in Wootility).</summary>
    bool SwitchProfile(int profileIndex);

    /// <summary>To the next (+1) or previous (-1) profile that is set up, counted from the one the keyboard has now.</summary>
    bool CycleProfile(int direction);
}
