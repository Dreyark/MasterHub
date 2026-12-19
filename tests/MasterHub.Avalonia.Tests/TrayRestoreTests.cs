using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using AppType = global::MasterHub.Avalonia.App;

namespace MasterHub.UiTests;

/// <summary>
/// Autostart ("--autostart") hides the window into the tray as soon as it opens. Avalonia raises Window.Opened on every
/// Show(), not only the first, so a permanent handler hid the window again right after each tray click - the tray worked,
/// the window never came back.
/// </summary>
public class TrayRestoreTests
{
    /// <summary>Same contract as <see cref="TrayService"/>: MinimizeToTray hides, RestoreFromTray shows.</summary>
    private sealed class FakeTray : ITrayService
    {
        private readonly Window _window;
        public FakeTray(Window window) => _window = window;
        public bool IsMinimizedToTray { get; private set; }
        public bool IsExiting => false;
        public void Initialize(Window window) { }
        public void MinimizeToTray() { if (IsMinimizedToTray) return; IsMinimizedToTray = true; _window.Hide(); }
        public void RestoreFromTray() { IsMinimizedToTray = false; _window.Show(); _window.WindowState = WindowState.Normal; _window.Activate(); }
        public void ExitApplication() { }
        public void Dispose() { }
    }

    [AvaloniaFact]
    public void AfterAutostartHide_RestoringFromTheTray_ShowsTheWindowAndKeepsItVisible()
    {
        var window = new Window();
        var tray = new FakeTray(window);
        AppType.HideOnFirstOpen(window, tray);

        window.Show();
        Assert.False(window.IsVisible);          // autostart: straight into the tray
        Assert.True(tray.IsMinimizedToTray);

        tray.RestoreFromTray();                  // the user clicks the tray icon
        Assert.True(window.IsVisible);
        Assert.False(tray.IsMinimizedToTray);

        window.Close();
    }

    [AvaloniaFact]
    public void TheWindow_CanGoToTheTrayAndBackRepeatedly()
    {
        var window = new Window();
        var tray = new FakeTray(window);
        AppType.HideOnFirstOpen(window, tray);
        window.Show();

        for (int i = 0; i < 3; i++)
        {
            tray.RestoreFromTray();
            Assert.True(window.IsVisible, $"restore #{i + 1}");
            tray.MinimizeToTray();
            Assert.False(window.IsVisible, $"minimize #{i + 1}");
        }

        window.Close();
    }
}
