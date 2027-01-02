namespace MasterHub.Core.Razer;

/// <summary>Charge of a wireless Razer mouse.</summary>
public readonly record struct RazerBattery(int Percent, bool IsCharging);

/// <summary>
/// Controls a Razer mouse directly over HID. The mouse is looked for on the first call, and again when it no longer answers.
/// A call waits for the mouse, so it does not belong on the UI thread.
/// </summary>
public interface IRazerService
{
    /// <summary>Model of the mouse found last, "" when there was none yet.</summary>
    string ConnectedDeviceName { get; }

    /// <summary>Sets the sensitivity (100 … 35 000). False when there is no mouse or it refused.</summary>
    bool SetDpi(int dpi);

    /// <summary>To the next stage above (+1) or below (-1) the sensitivity the mouse has now.</summary>
    bool CycleDpi(int direction);

    /// <summary>To the next stage above, and from the last one back to the first.</summary>
    bool CycleDpiNext();

    /// <summary>Sets the polling rate in Hz. False when there is no mouse, or it does not know this rate.</summary>
    bool SetPollingRate(int hz);

    bool CyclePollingRate(int direction);

    bool CyclePollingRateNext();

    /// <summary>The charge, or <c>null</c> without a mouse or for one without a battery. A sleeping mouse keeps its last known charge.</summary>
    RazerBattery? ReadBattery();
}
