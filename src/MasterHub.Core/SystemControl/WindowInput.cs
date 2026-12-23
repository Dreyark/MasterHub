using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.SystemControl;

/// <summary>
/// Sends keys to one particular window. Windows delivers keys to whatever is in front, so they are sent only when the window exists and
/// really came to the front; otherwise nothing is sent and the caller hears <c>false</c>. The window that was in front gets the focus back.
/// </summary>
public class WindowInput
{
    private const int WaitStepMs = 15;
    private const int WaitSteps = 20;
    private const int SettleMs = 40;

    /// <summary>A window of the program: the one in front if it is the program's, otherwise its main window. Zero = none (not running, or only in the tray).</summary>
    public virtual IntPtr WindowOf(string processName)
    {
        IntPtr front = Foreground();
        IntPtr main = IntPtr.Zero;
        try
        {
            GetWindowThreadProcessId(front, out uint frontProcess);
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    if (front != IntPtr.Zero && process.Id == frontProcess) return front;
                    if (main == IntPtr.Zero) main = process.MainWindowHandle;
                }
            }
        }
        catch (Exception swallowed) { AppLog.Ignored(swallowed); }
        return main;
    }

    public async Task<bool> SendAsync(IntPtr window, Action send, CancellationToken ct = default)
    {
        if (window == IntPtr.Zero) return false;

        IntPtr before = Foreground();
        if (window == before)
        {
            send();
            return true;
        }

        BringToFront(window);
        try
        {
            for (int i = 0; Foreground() != window; i++)
            {
                if (i == WaitSteps) return false;   // Windows did not let it through, or something else came to the front
                await Task.Delay(WaitStepMs, ct).ConfigureAwait(false);
            }

            send();
            await Task.Delay(SettleMs, ct).ConfigureAwait(false);   // the window reads the keys before it loses the focus
            return true;
        }
        finally
        {
            // only when the focus is still where it was put: a window the user picked meanwhile keeps it
            if (before != IntPtr.Zero && Foreground() == window) BringToFront(before);
        }
    }

    protected virtual IntPtr Foreground() => GetForegroundWindow();

    protected virtual void BringToFront(IntPtr window)
    {
        if (IsIconic(window)) ShowWindowAsync(window, SW_RESTORE);

        // Windows lets a program change the front window only if it sent the last input; an empty mouse event (no movement, no button) counts
        var nothing = new INPUT[1];
        SendInput(1, nothing, Marshal.SizeOf<INPUT>());
        SetForegroundWindow(window);
    }

    private const int SW_RESTORE = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public UIntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public MOUSEINPUT mi; }   // type 0 = mouse

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] inputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
