using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MasterHub.Core.Media;

/// <summary>
/// Reads the track and its cover from the media controls of Windows (<c>GlobalSystemMediaTransportControlsSessionManager</c>): the same picture
/// Windows shows next to its volume slider. Nothing leaves the PC and no account is needed. The few calls are made by hand, because the ready
/// projection would add the whole Windows SDK (about 25 MB) to the program. The slot numbers are those of <c>Windows.Media.winmd</c>.
/// </summary>
internal sealed unsafe class WindowsMediaCover : ICoverSource
{
    private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private const int WaitMs = 2000;
    private const int MaxBytes = 8 * 1024 * 1024;

    private static readonly Guid ManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid Stream = new("0000000c-0000-0000-c000-000000000046");

    // IUnknown has 3 slots and IInspectable 3 more, so the first method of a WinRT interface is number 6
    private const int ManagerRequest = 6, ManagerCurrentSession = 6, SessionProperties = 7, PropertiesTitle = 6, PropertiesArtist = 9,
        PropertiesAlbum = 10, PropertiesThumbnail = 15, ReferenceOpenRead = 6, OperationResults = 8, InfoStatus = 7, InfoError = 8, StreamRead = 3;

    private IntPtr _manager;
    private IntPtr _properties;

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr classId, in Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int CreateStreamOverRandomAccessStream(IntPtr stream, in Guid iid, out IntPtr result);

    public string? CurrentTrack()
    {
        Free(ref _properties);
        if (_manager == IntPtr.Zero) _manager = RequestManager();

        IntPtr session = Get(_manager, ManagerCurrentSession);
        if (session == IntPtr.Zero) return null;
        try { _properties = Await(Get(session, SessionProperties)); }
        finally { Marshal.Release(session); }
        if (_properties == IntPtr.Zero) return null;

        string track = $"{Text(_properties, PropertiesArtist)}\n{Text(_properties, PropertiesAlbum)}\n{Text(_properties, PropertiesTitle)}";
        return track.Trim().Length == 0 ? null : track;
    }

    public byte[]? ReadCover()
    {
        if (_properties == IntPtr.Zero) return null;
        IntPtr reference = Get(_properties, PropertiesThumbnail);
        if (reference == IntPtr.Zero) return null;

        IntPtr opened = IntPtr.Zero, stream = IntPtr.Zero;
        try
        {
            opened = Await(Get(reference, ReferenceOpenRead));
            if (opened == IntPtr.Zero) return null;
            Check(CreateStreamOverRandomAccessStream(opened, Stream, out stream));
            return ReadAll(stream);
        }
        finally
        {
            Free(ref stream);
            Free(ref opened);
            Marshal.Release(reference);
        }
    }

    private static IntPtr RequestManager()
    {
        Check(WindowsCreateString(ManagerClass, ManagerClass.Length, out IntPtr name));
        try
        {
            Check(RoGetActivationFactory(name, ManagerStatics, out IntPtr factory));
            try { return Await(Get(factory, ManagerRequest)); }
            finally { Marshal.Release(factory); }
        }
        finally { WindowsDeleteString(name); }
    }

    private static byte[]? ReadAll(IntPtr stream)
    {
        var read = (delegate* unmanaged[Stdcall]<IntPtr, byte*, uint, uint*, int>)Slot(stream, StreamRead);
        using var all = new System.IO.MemoryStream();
        var part = new byte[32 * 1024];
        while (true)
        {
            uint got = 0;
            fixed (byte* p = part) Check(read(stream, p, (uint)part.Length, &got));
            if (got == 0) return all.Length == 0 ? null : all.ToArray();
            all.Write(part, 0, (int)got);
            if (all.Length > MaxBytes) return null;
        }
    }

    /// <summary>Waits for an <c>IAsyncOperation</c>, frees it and hands back its result (an interface, or zero).</summary>
    private static IntPtr Await(IntPtr operation)
    {
        if (operation == IntPtr.Zero) return IntPtr.Zero;
        IntPtr info = IntPtr.Zero;
        try
        {
            Check(Marshal.QueryInterface(operation, AsyncInfo, out info));
            var status = (delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(info, InfoStatus);
            for (long end = Environment.TickCount64 + WaitMs; ;)
            {
                int state;
                Check(status(info, &state));
                if (state == 1) return Get(operation, OperationResults);
                if (state != 0)
                {
                    int error = 0;
                    ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Slot(info, InfoError))(info, &error);
                    Check(error);
                    return IntPtr.Zero;   // cancelled
                }
                if (Environment.TickCount64 > end) throw new TimeoutException();
                Thread.Sleep(5);
            }
        }
        finally
        {
            Free(ref info);
            Marshal.Release(operation);
        }
    }

    private static void* Slot(IntPtr obj, int number) => (*(void***)obj)[number];

    /// <summary>Calls a method without arguments that hands back one pointer.</summary>
    private static IntPtr Get(IntPtr obj, int slot)
    {
        IntPtr result = IntPtr.Zero;
        Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(obj, slot))(obj, &result));
        return result;
    }

    private static string Text(IntPtr obj, int slot)
    {
        IntPtr hstring = Get(obj, slot);
        if (hstring == IntPtr.Zero) return "";   // an empty HSTRING is a null pointer
        try
        {
            char* text = WindowsGetStringRawBuffer(hstring, out uint length);
            return new string(text, 0, (int)length);
        }
        finally { WindowsDeleteString(hstring); }
    }

    private static void Check(int hresult) => Marshal.ThrowExceptionForHR(hresult);

    private static void Free(ref IntPtr obj)
    {
        if (obj != IntPtr.Zero) Marshal.Release(obj);
        obj = IntPtr.Zero;
    }

    public void Dispose()
    {
        Free(ref _properties);
        Free(ref _manager);
        GC.SuppressFinalize(this);
    }

    ~WindowsMediaCover()
    {
        Free(ref _properties);
        Free(ref _manager);
    }
}
