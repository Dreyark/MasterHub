using System;
using System.Linq;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia;

/// <summary>Start-up behaviour of the desktop app that does not belong in the service set-up: what happens to the window, and the small things that wait for the first window.</summary>
public partial class App
{
    /// <summary>Tray start (autostart, or an instance the crash guard started) and "What's new" after an update.</summary>
    private static void ConfigureWindowStartup(IClassicDesktopStyleApplicationLifetime desktop, MainWindow mainWindow, AppSettingsModel appSettings)
    {
        bool isAutostart = desktop.Args?.Any(a => a.Equals("--autostart", StringComparison.OrdinalIgnoreCase) || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) == true;
        // an instance the crash guard started opens in the tray whatever the setting says (T-35 #6)
        bool wasRestarted = desktop.Args?.Any(a => a.Equals(MasterHub.Core.Devices.HardwareWatchdog.RestartedArg, StringComparison.OrdinalIgnoreCase)) == true;
        if ((isAutostart && appSettings.StartMinimizedToTray) || wasRestarted)
            HideOnFirstOpen(mainWindow, Services.GetRequiredService<ITrayService>());

        // T-32: "What's new" once after an update, when the main window is on screen (not while the app sits in the tray)
        try
        {
            var whatsNew = new WhatsNewLauncher(Services.GetRequiredService<IProfileService>(),
                typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0), MasterHub.Core.Updates.ChangelogResource.Read(),
                releases => WhatsNewLauncher.ShowWindow(mainWindow, releases));
            if (whatsNew.IsPending)
                mainWindow.Opened += (s, e) => global::Avalonia.Threading.Dispatcher.UIThread.Post(() => whatsNew.TryShow(() => mainWindow.IsVisible));
        }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write($"[WhatsNew] not started: {ex.GetType().Name}"); }
    }

    /// <summary>The "Link app…" list of recently seen programs, and the banner after a crash.</summary>
    private static void StartSmallServices()
    {
        // T-01: the "Link app…" picker also offers programs that were in front lately. Fed by what already watches the front
        // window (Smart Profiles while a rule exists, the usage counter while the assistant is on) - no watching of its own.
        try
        {
            var recent = Services.GetRequiredService<MasterHub.Core.Apps.IRecentAppsService>();
            Services.GetRequiredService<ISmartProfileService>().ForegroundWindowChanged += recent.Record;
            Services.GetRequiredService<MasterHub.Core.Profiles.Auto.IAppUsageService>().AppInFront += name => recent.Record(name, "");
        }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write($"[RecentApps] not started: {ex.GetType().Name}"); }

        // T-35 #6: a crash since the last look is told once, with where the (scrubbed) report is
        try
        {
            MasterHub.Core.Devices.CrashReportNotice.ShowIfUnseen(new MasterHub.Core.Devices.CrashReportStore(), MasterHub.Core.Notices.NoticeCenter.Shared,
                (key, fallback) => LocalizationService.Instance.GetString(key, fallback));
        }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write($"[CrashReport] banner not shown: {ex.GetType().Name}"); }
    }

    /// <summary>
    /// Autostart with "start minimised": sends the window to the tray when it first opens. Avalonia raises
    /// <c>Opened</c> on every <c>Show()</c>, so the handler must detach itself - left attached, it hid the window again
    /// right after each tray click (<c>RestoreFromTray</c> -> <c>Show()</c> -> <c>Opened</c> -> <c>MinimizeToTray</c>).
    /// </summary>
    internal static void HideOnFirstOpen(global::Avalonia.Controls.Window window, ITrayService tray)
    {
        void OnOpened(object? sender, EventArgs e)
        {
            window.Opened -= OnOpened;
            tray.MinimizeToTray();
        }
        window.Opened += OnOpened;
    }
}
