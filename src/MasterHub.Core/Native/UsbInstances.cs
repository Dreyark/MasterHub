using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace MasterHub.Core.Native;

/// <summary>
/// The USB devices that are plugged in, as Windows names them (<c>USB\VID_2516&amp;PID_131E\serial</c>). Asked from the device manager directly:
/// the same question through WMI took over 100 ms, and the search for modules asks it every two seconds (P-08).
/// </summary>
internal static class UsbInstances
{
    private const int EnumeratorFilter = 0x1, PresentFilter = 0x100;
    private const int Success = 0, BufferTooSmall = 0x1A;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_List_SizeW")]
    private static extern int GetListSize(out int length, string filter, int flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_ID_ListW")]
    private static extern int GetList(string filter, [Out] char[] buffer, int length, int flags);

    /// <returns>Nothing when Windows does not answer.</returns>
    public static IReadOnlyList<string> Present()
    {
        const int flags = EnumeratorFilter | PresentFilter;
        for (int attempt = 0; attempt < 3; attempt++)   // a device plugged in between the two calls makes the list longer
        {
            if (GetListSize(out int length, "USB", flags) != Success || length <= 0) return [];
            var buffer = new char[length];
            int result = GetList("USB", buffer, length, flags);
            if (result == Success) return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (result != BufferTooSmall) return [];
        }
        return [];
    }
}
