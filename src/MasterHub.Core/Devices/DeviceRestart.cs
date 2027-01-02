using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using MasterHub.Core.Models;

namespace MasterHub.Core.Devices;

/// <summary>What came of the "Restart module" button.</summary>
public enum ModuleRestartResult
{
    /// <summary>The module was restarted and works again.</summary>
    Answers = 0,

    /// <summary>The module was restarted, but it still does not answer.</summary>
    StillSilent = 1,

    /// <summary>The user said no when Windows asked for permission.</summary>
    Declined = 2,

    /// <summary>There is nothing to restart: the module answers by now, or it was taken off.</summary>
    NotNeeded = 3,

    /// <summary>Windows could not restart the module.</summary>
    Failed = 4
}

/// <summary>What Windows did with the request to restart one USB device.</summary>
internal enum DeviceRestartOutcome { Done, Declined, Failed }

/// <summary>
/// Restarts one module the way Device Manager would: <c>pnputil /restart-device</c> for exactly that device. It needs administrator rights, so
/// Windows asks the user first. Only a device of the deck's maker with a serial number is ever named, because the command runs elevated.
/// </summary>
internal static partial class DeviceRestart
{
    private const ushort DeckVendor = 0x2516;
    private const int DeclinedByUser = 1223;     // ERROR_CANCELLED
    private const int RestartWindowsToo = 3010;  // ERROR_SUCCESS_REBOOT_REQUIRED: the device was restarted
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    [GeneratedRegex(@"\A[A-Za-z0-9]{4,64}\z")]
    private static partial Regex PlainSerial();

    /// <summary>The name Windows gives the module, or <c>null</c> when this device must not be touched.</summary>
    public static string? InstanceId(DeviceInfo device) =>
        device.VendorId == DeckVendor && device.ProductId != 0 && PlainSerial().IsMatch(device.SerialNumber ?? "")
            ? $@"USB\VID_{device.VendorId:X4}&PID_{device.ProductId:X4}\{device.SerialNumber}"
            : null;

    /// <summary>The command, with the full path of the tool: a program that runs elevated is never looked up in the search path.</summary>
    public static ProcessStartInfo? Command(DeviceInfo device) => InstanceId(device) is not { } id ? null :
        new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"))
        {
            ArgumentList = { "/restart-device", id },
            Verb = "runas",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

    /// <param name="start">Runs the command and gives its exit code (<c>null</c> = it did not end in time). Tests put their own here.</param>
    public static DeviceRestartOutcome Run(DeviceInfo device, Func<ProcessStartInfo, int?>? start, Action<string> log)
    {
        if (start == null && TestCopy.IsOn) return DeviceRestartOutcome.Failed;   // the real deck belongs to the app in use
        if (Command(device) is not { } command)
        {
            log("The module was not restarted: it has no serial number that names it to Windows.");
            return DeviceRestartOutcome.Failed;
        }
        try
        {
            int? code = (start ?? Start)(command);
            log(code == null ? "pnputil did not finish in time." : $"pnputil ended with code {code}.");
            return code is 0 or RestartWindowsToo ? DeviceRestartOutcome.Done : DeviceRestartOutcome.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == DeclinedByUser)
        {
            log("The module was not restarted: Windows was not given permission.");
            return DeviceRestartOutcome.Declined;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            log($"pnputil could not be started: {ex.Message}");
            return DeviceRestartOutcome.Failed;
        }
    }

    private static int? Start(ProcessStartInfo command)
    {
        using var process = Process.Start(command);
        return process != null && process.WaitForExit(Limit) ? process.ExitCode : null;
    }
}
