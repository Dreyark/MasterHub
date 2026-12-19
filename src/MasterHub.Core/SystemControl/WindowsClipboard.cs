using System;
using System.Runtime.InteropServices;

namespace MasterHub.Core.SystemControl;

/// <summary>The Win32 clipboard behind <see cref="IClipboardAccess"/> (Unicode text only).</summary>
internal sealed class WindowsClipboard : IClipboardAccess
{
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern int CountClipboardFormats();
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalFree(IntPtr memory);

    public uint Sequence => GetClipboardSequenceNumber();

    public ClipboardKind Read(out string text)
    {
        text = "";
        if (!OpenClipboard(IntPtr.Zero)) return ClipboardKind.Other;
        try
        {
            if (CountClipboardFormats() == 0) return ClipboardKind.Empty;
            IntPtr data = GetClipboardData(CF_UNICODETEXT);
            if (data == IntPtr.Zero) return ClipboardKind.Other;
            IntPtr locked = GlobalLock(data);
            if (locked == IntPtr.Zero) return ClipboardKind.Other;
            text = Marshal.PtrToStringUni(locked) ?? "";
            GlobalUnlock(data);
            return ClipboardKind.Text;
        }
        finally
        {
            CloseClipboard();
        }
    }

    public bool SetText(string text)
    {
        if (!OpenClipboard(IntPtr.Zero)) return false;
        IntPtr memory = IntPtr.Zero;
        bool handedOver = false;
        try
        {
            EmptyClipboard();
            memory = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)((text.Length + 1) * 2));
            if (memory == IntPtr.Zero) return false;
            IntPtr target = GlobalLock(memory);
            if (target == IntPtr.Zero) return false;
            Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
            Marshal.WriteInt16(target, text.Length * 2, 0);
            GlobalUnlock(memory);
            handedOver = SetClipboardData(CF_UNICODETEXT, memory) != IntPtr.Zero;
            return handedOver;
        }
        finally
        {
            CloseClipboard();
            if (!handedOver && memory != IntPtr.Zero) GlobalFree(memory);   // Windows owns it only after a successful set
        }
    }

    public void Clear()
    {
        if (!OpenClipboard(IntPtr.Zero)) return;
        try { EmptyClipboard(); }
        finally { CloseClipboard(); }
    }
}
