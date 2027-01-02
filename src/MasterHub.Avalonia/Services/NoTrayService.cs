using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace MasterHub.Avalonia.Services;

/// <summary>The test copy has no icon in the tray (two of the same would be mixed up): "to the tray" sends its window to the taskbar.</summary>
public sealed class NoTrayService : ITrayService
{
    private Window? _window;

    public bool IsMinimizedToTray => false;
    public bool IsExiting { get; private set; }

    public void Initialize(Window window) => _window = window;

    public void MinimizeToTray()
    {
        if (_window != null) _window.WindowState = WindowState.Minimized;
    }

    public void RestoreFromTray()
    {
        if (_window == null) return;
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void ExitApplication()
    {
        IsExiting = true;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        else _window?.Close();
    }

    public void Dispose() { }
}
