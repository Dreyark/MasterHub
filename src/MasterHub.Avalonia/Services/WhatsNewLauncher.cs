using System;
using System.Collections.Generic;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.Views.Pages;
using MasterHub.Core.Profiles;
using MasterHub.Core.Updates;

namespace MasterHub.Avalonia.Services;

/// <summary>
/// Shows "What's new" once after an update (T-32), when the main window is on screen. A new install only writes the version down. The window
/// is not shown while the app sits in the tray (autostart): it waits until the user opens the main window, and is written down as seen only
/// when it really was shown.
/// </summary>
public sealed class WhatsNewLauncher
{
    private readonly IProfileService _profiles;
    private readonly Func<IReadOnlyList<ChangelogEntry>, Action> _show;
    private readonly WhatsNewDecision _decision;
    private readonly string _current;
    private bool _done;

    /// <param name="show">Opens the window for the releases and returns how to close it; tests give a recorder.</param>
    public WhatsNewLauncher(IProfileService profiles, Version running, string changelog, Func<IReadOnlyList<ChangelogEntry>, Action>? show = null)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _current = ChangelogParser.Normalize(running).ToString();
        _decision = WhatsNew.Decide(ChangelogParser.Parse(changelog), running, _profiles.GetAppSettings().WhatsNewSeenVersion);
        _show = show ?? (_ => () => { });

        if (_decision.RememberNow) Remember();
        _done = _decision.Show.Count == 0;
    }

    /// <summary>True while there is something to show that has not been shown yet.</summary>
    public bool IsPending => !_done;

    /// <summary>Called when the main window may be on screen: shows the window once, if there is one to show.</summary>
    public bool TryShow(Func<bool> mainWindowIsVisible)
    {
        if (_done || !mainWindowIsVisible()) return false;

        _done = true;
        _show(_decision.Show);
        Remember();
        return true;
    }

    private void Remember()
    {
        var settings = _profiles.GetAppSettings();
        if (settings.WhatsNewSeenVersion == _current) return;
        settings.WhatsNewSeenVersion = _current;
        _profiles.SaveAppSettings(settings);
    }

    /// <summary>The real window, owned by the main window.</summary>
    public static Action ShowWindow(global::Avalonia.Controls.Window owner, IReadOnlyList<ChangelogEntry> releases)
    {
        var window = new WhatsNewWindow(new WhatsNewViewModel(releases));
        window.Show(owner);
        return window.Close;
    }
}
