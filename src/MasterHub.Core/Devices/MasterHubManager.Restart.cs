using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Models;

namespace MasterHub.Core.Devices;

/// <summary>The "Restart module" button: a stuck module is restarted by Windows instead of being taken off the base (T-35 #7).</summary>
public partial class MasterHubManager
{
    /// <summary>How often and how long the module is looked for after the restart: 10 seconds.</summary>
    private const int RestartLooks = 20, RestartLookPauseMs = 500;

    private int _restarting;

    /// <summary>
    /// Restarts one of the <see cref="UnresponsiveModules"/>. Windows asks the user for permission. Call it only when the user asked for it:
    /// the app never does this by itself, and neither the local API nor an MCP tool can.
    /// </summary>
    public Task<ModuleRestartResult> RestartModuleAsync(string displayName) => Task.Run(() => RestartModule(displayName));

    /// <summary>Asks Windows to restart the device. Tests and the virtual deck have their own answer.</summary>
    internal virtual DeviceRestartOutcome RestartDevice(DeviceInfo device) => DeviceRestart.Run(device, start: null, Log);

    private ModuleRestartResult RestartModule(string displayName)
    {
        if (Interlocked.Exchange(ref _restarting, 1) != 0) return ModuleRestartResult.Failed;
        try
        {
            DeviceInfo? device;
            lock (_syncLock)
            {
                if (MustLeaveModules || _silent.SerialOf(displayName) is not { } serial) return ModuleRestartResult.NotNeeded;
                device = ConnectedDevices.FirstOrDefault(d => d.SerialNumber == serial);
                if (device == null) return ModuleRestartResult.NotNeeded;
                _silent.Hold(serial);   // nobody knocks on it while the question of Windows is open
            }

            Log($"Restarting the module {displayName}: the user asked for it.");
            var outcome = RestartDevice(device);
            if (outcome != DeviceRestartOutcome.Done)
            {
                if (_silent.NameOf(device.SerialNumber) != null) _silent.Add(device.SerialNumber, displayName);
                return outcome == DeviceRestartOutcome.Declined ? ModuleRestartResult.Declined : ModuleRestartResult.Failed;
            }

            _silent.Remove(device.SerialNumber);
            for (int look = 0; look < RestartLooks; look++)
            {
                Wait(RestartLookPauseMs);
                if (MustLeaveModules) return ModuleRestartResult.NotNeeded;   // the app closes, or the deck was paused meanwhile
                SyncConnectedDevices();
                if (ModuleHandle(device.ModuleType) is { IsValid: true }) return ModuleRestartResult.Answers;
                if (_silent.NameOf(device.SerialNumber) != null) return ModuleRestartResult.StillSilent;
            }
            return ModuleRestartResult.StillSilent;
        }
        finally
        {
            Volatile.Write(ref _restarting, 0);
        }
    }
}
