using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MasterHub.Core.Native;

/// <summary>One HID interface of a connected mouse or keyboard.</summary>
/// <param name="Path">The path Windows opens it by.</param>
/// <param name="InputReportLength">Bytes of an answer read with <see cref="IHidLink.Read"/>; 0 when the interface has none.</param>
/// <param name="FeatureReportLength">Bytes of a feature report; 0 when the interface has none.</param>
internal readonly record struct HidInterface(string Path, ushort ProductId, string ProductName, ushort UsagePage, int InputReportLength, int FeatureReportLength);

/// <summary>
/// Finds and opens the HID interfaces of other makers' devices (Razer, Wooting). The modules of the deck do <b>not</b> go through here:
/// they have their own transport with the guard against forbidden reports.
/// </summary>
internal interface IHidDevices
{
    /// <summary>The interfaces of the given makers that are connected now, in the order of Windows.</summary>
    IReadOnlyList<HidInterface> Find(params ushort[] vendorIds);

    /// <summary>Opens an interface for feature reports, or also for reading answers. <c>null</c> when Windows refuses.</summary>
    IHidLink? Open(string path, bool forReading);
}

/// <summary>An open HID interface.</summary>
internal interface IHidLink : IDisposable
{
    bool SetFeature(byte[] report);

    bool GetFeature(byte[] report);

    /// <summary>Waits for one input report and returns its length; 0 when none came in time.</summary>
    int Read(byte[] buffer, int timeoutMs);
}

/// <inheritdoc cref="IHidDevices"/>
internal sealed class WindowsHidDevices : IHidDevices
{
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, OpenExisting = 3, ShareReadWrite = 3, FlagOverlapped = 0x40000000;
    private const int PresentInterfaces = 0x12;
    private static readonly Guid HidClass = new("4D1E55B2-F16F-11CF-88CB-001111000030");

    public IReadOnlyList<HidInterface> Find(params ushort[] vendorIds)
    {
        var found = new List<HidInterface>();
        if (TestCopy.IsOn) return found;   // these devices belong to the app in use: two programs asking one mouse would read each other's answers

        Guid hid = HidClass;
        IntPtr set = SetupDiGetClassDevs(ref hid, IntPtr.Zero, IntPtr.Zero, PresentInterfaces);
        if (set == IntPtr.Zero || set == -1) return found;
        try
        {
            var item = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hid, i, ref item); i++)
            {
                string? path = PathOf(set, ref item);
                if (path == null || !Array.Exists(vendorIds, id => path.Contains($"vid_{id:x4}", StringComparison.OrdinalIgnoreCase))) continue;
                if (Describe(path) is { } device) found.Add(device);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return found;
    }

    public IHidLink? Open(string path, bool forReading)
    {
        var handle = forReading
            ? CreateFile(path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, FlagOverlapped, IntPtr.Zero)
            : CreateFile(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return new Link(handle);
        handle.Dispose();
        return null;
    }

    private static string? PathOf(IntPtr set, ref SP_DEVICE_INTERFACE_DATA item)
    {
        int size = 0;
        SetupDiGetDeviceInterfaceDetail(set, ref item, IntPtr.Zero, 0, ref size, IntPtr.Zero);
        if (size == 0) return null;
        IntPtr detail = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
            return SetupDiGetDeviceInterfaceDetail(set, ref item, detail, size, ref size, IntPtr.Zero) ? Marshal.PtrToStringUni(detail + 4) : null;
        }
        finally { Marshal.FreeHGlobal(detail); }
    }

    private static HidInterface? Describe(string path)
    {
        using var handle = CreateFile(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        var about = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
        if (handle.IsInvalid || !HidD_GetAttributes(handle, ref about) || !HidD_GetPreparsedData(handle, out IntPtr parsed)) return null;
        try
        {
            if (HidP_GetCaps(parsed, out HIDP_CAPS caps) < 0) return null;
            var name = new StringBuilder(256);
            string product = HidD_GetProductString(handle, name, name.Capacity * sizeof(char)) ? name.ToString().Trim() : "";
            return new HidInterface(path, about.ProductID, product, caps.UsagePage, caps.InputReportByteLength, caps.FeatureReportByteLength);
        }
        finally { HidD_FreePreparsedData(parsed); }
    }

    private sealed class Link(SafeFileHandle handle) : IHidLink
    {
        public bool SetFeature(byte[] report) => HidD_SetFeature(handle, report, report.Length);

        public bool GetFeature(byte[] report) => HidD_GetFeature(handle, report, report.Length);

        /// <summary>
        /// The buffer and the OVERLAPPED live outside the managed heap, and the call does not return before Windows is done with them:
        /// a cancelled read may still write its answer, and memory that was moved or given back meanwhile would be damaged.
        /// </summary>
        public int Read(byte[] buffer, int timeoutMs)
        {
            using var done = new ManualResetEvent(false);
            IntPtr overlapped = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
            IntPtr data = Marshal.AllocHGlobal(buffer.Length);
            try
            {
                Marshal.StructureToPtr(new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() }, overlapped, false);
                if (!ReadFile(handle, data, buffer.Length, IntPtr.Zero, overlapped) && Marshal.GetLastWin32Error() != 997 /* ERROR_IO_PENDING */) return 0;

                if (!done.WaitOne(timeoutMs)) CancelIoEx(handle, overlapped);
                if (!GetOverlappedResult(handle, overlapped, out int read, true)) return 0;
                Marshal.Copy(data, buffer, 0, read);
                return read;
            }
            finally
            {
                Marshal.FreeHGlobal(data);
                Marshal.FreeHGlobal(overlapped);
            }
        }

        public void Dispose() => handle.Dispose();
    }

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr parent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr device, ref Guid classGuid, int index, ref SP_DEVICE_INTERFACE_DATA item);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA item, IntPtr detail, int size, ref int needed, IntPtr device);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadFile(SafeFileHandle file, IntPtr buffer, int size, IntPtr read, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(SafeFileHandle file, IntPtr overlapped, out int transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle file, IntPtr overlapped);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle device, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(SafeFileHandle device, StringBuilder buffer, int bytes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr parsed);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr parsed);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern int HidP_GetCaps(IntPtr parsed, out HIDP_CAPS caps);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_SetFeature(SafeFileHandle device, byte[] report, int length);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetFeature(SafeFileHandle device, byte[] report, int length);

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }
}
