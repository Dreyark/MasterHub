using System;
using System.Runtime.InteropServices;
using System.Threading;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// Icons of Microsoft Store (AppX/MSIX) apps (T-34 #1). They are asked from the Windows shell by the app's AUMID
/// (<c>shell:AppsFolder\PackageFamily!App</c>), never by a path inside the package, which changes with every update.
/// </summary>
public partial class AppIconExtractorService
{
    private const string AppsFolderPrefix = @"shell:AppsFolder\";

    public static bool IsStoreAppTarget(string? target) =>
        target?.Trim() is { } t && t.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase) && t.Length > AppsFolderPrefix.Length;

    private static SKBitmap? ExtractStoreAppIcon(string target)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return ReadShellImage(target, 256);

        // the shell's picture factory wants a single-threaded apartment; background callers do not have one
        SKBitmap? result = null;
        var thread = new Thread(() => result = ReadShellImage(target, 256)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread.Join(TimeSpan.FromSeconds(5)) ? result : null;
    }

    private static SKBitmap? ReadShellImage(string target, int size)
    {
        IntPtr bitmap = IntPtr.Zero;
        IntPtr screen = IntPtr.Zero;
        object? item = null;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(target, IntPtr.Zero, ref iid, out item) != 0 || item is not IShellItemImageFactory factory) return null;

            const int biggerSizeOk = 0x1, iconOnly = 0x4;
            if (factory.GetImage(new ShellSize { Width = size, Height = size }, biggerSizeOk | iconOnly, out bitmap) != 0 || bitmap == IntPtr.Zero) return null;
            if (GetObjectW(bitmap, Marshal.SizeOf<ShellBitmap>(), out var info) == 0 || info.Width <= 0 || info.Height == 0) return null;

            int width = info.Width, height = Math.Abs(info.Height);
            var header = new ShellBitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };   // negative: top row first
            var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));

            screen = CreateCompatibleDC(IntPtr.Zero);
            if (GetDIBits(screen, bitmap, 0, (uint)height, result.GetPixels(), ref header, 0) == 0)
            {
                result.Dispose();
                return null;
            }
            return result;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or System.IO.FileNotFoundException or InvalidCastException)
        {
            return null;   // the app is not (or no longer) installed
        }
        finally
        {
            if (screen != IntPtr.Zero) DeleteDC(screen);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(ShellSize size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellSize
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShellBitmapHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ColorsUsed;
        public uint ColorsImportant;
        public uint FirstColor;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid,
        [MarshalAs(UnmanagedType.IUnknown)] out object item);

    [DllImport("gdi32.dll")]
    private static extern int GetObjectW(IntPtr handle, int size, out ShellBitmap info);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr bitmap, uint start, uint lines, IntPtr bits, ref ShellBitmapHeader header, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);
}
