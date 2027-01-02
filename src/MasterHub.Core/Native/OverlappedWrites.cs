using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MasterHub.Core.Native;

/// <summary>
/// Writes the reports of one picture with several of them on their way at once (P-07), in the order they were given. Every report has its own
/// memory until Windows is done with it; <see cref="Dispose"/> calls back what is still on its way and waits for it before it frees anything.
/// For one thread and one picture.
/// </summary>
internal sealed class OverlappedWrites : IDisposable
{
    public const int InFlight = 8;

    /// <summary>A report that did not arrive in time.</summary>
    public const int TimedOut = -2;

    private const uint TimeoutMs = 2000;
    private const int ErrorIoPending = 997, ErrorIoIncomplete = 996, WaitTimeout = 258;

    // the plain handle: the caller keeps it open for as long as this object lives, also while the module is being closed
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteFile(IntPtr file, IntPtr buffer, uint length, IntPtr written, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResultEx(IntPtr file, IntPtr overlapped, out uint transferred, uint milliseconds, bool alertable);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetOverlappedResult(IntPtr file, IntPtr overlapped, out uint transferred, bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(IntPtr file, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEvent(IntPtr attributes, bool manualReset, bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static readonly int OverlappedSize = Marshal.SizeOf<NativeOverlapped>();

    private readonly IntPtr _file;
    private readonly int _length;
    private readonly IntPtr[] _events;
    private readonly IntPtr _memory;
    private long _sent, _done;
    private bool _disposed;

    /// <param name="reports">How many reports the picture has: a small one does not need every place.</param>
    public OverlappedWrites(IntPtr file, int reportLength, int reports)
    {
        _file = file;
        _length = reportLength;
        _events = new IntPtr[Math.Clamp(reports, 1, InFlight)];
        _memory = Marshal.AllocHGlobal(_events.Length * (OverlappedSize + reportLength));
        for (int i = 0; i < _events.Length; i++) _events[i] = CreateEvent(IntPtr.Zero, true, false, null);
    }

    private IntPtr Overlapped(long write) => _memory + (int)(write % _events.Length) * OverlappedSize;

    private IntPtr Buffer(long write) => _memory + _events.Length * OverlappedSize + (int)(write % _events.Length) * _length;

    /// <summary>Hands one report to Windows; waits only when all places are taken. 0 = accepted.</summary>
    public int Write(byte[] report)
    {
        if (_sent - _done == _events.Length && FinishOldest() is not 0 and var failed) return failed;

        IntPtr signal = _events[_sent % _events.Length];
        if (signal == IntPtr.Zero) return -1;
        Marshal.Copy(report, 0, Buffer(_sent), _length);
        Marshal.StructureToPtr(new NativeOverlapped { EventHandle = signal }, Overlapped(_sent), false);
        if (!WriteFile(_file, Buffer(_sent), (uint)_length, IntPtr.Zero, Overlapped(_sent)) && Marshal.GetLastWin32Error() is not ErrorIoPending and var error)
            return error == 0 ? -1 : error;

        _sent++;
        return 0;
    }

    /// <summary>Waits until every report has arrived. 0 = all of them did.</summary>
    public int Finish()
    {
        while (_done < _sent)
            if (FinishOldest() is not 0 and var failed) return failed;
        return 0;
    }

    private int FinishOldest()
    {
        bool ok = GetOverlappedResultEx(_file, Overlapped(_done), out uint written, TimeoutMs, false);
        int error = ok ? 0 : Marshal.GetLastWin32Error();
        if (error is WaitTimeout or ErrorIoIncomplete) return TimedOut;   // still on its way: Dispose calls it back
        _done++;
        if (!ok) return error == 0 ? -1 : error;
        return written == _length ? 0 : -1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        for (long write = _done; write < _sent; write++) CancelIoEx(_file, Overlapped(write));
        for (long write = _done; write < _sent; write++) GetOverlappedResult(_file, Overlapped(write), out _, true);
        foreach (IntPtr signal in _events)
            if (signal != IntPtr.Zero) CloseHandle(signal);
        Marshal.FreeHGlobal(_memory);
    }
}
