using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.Views.Pages;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using MasterHub.Core.Updates;

namespace MasterHub.UiTests;

/// <summary>T-32: "What's new" is shown once after an update, only when the main window is on screen.</summary>
public sealed class WhatsNewUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_whatsnew_" + Guid.NewGuid().ToString("N"));

    private const string Log = """
        ## [0.2.0] - 2026-12-01

        ### Added
        - A new thing.

        ## [0.1.4] - 2026-11-15

        ### Fixed
        - An old thing.
        """;

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private ProfileService Profiles(string seen)
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var settings = profiles.GetAppSettings();
        settings.WhatsNewSeenVersion = seen;
        profiles.SaveAppSettings(settings);
        return profiles;
    }

    private string Saved => new ProfileService(_dir, new SecretProtectionService()).GetAppSettings().WhatsNewSeenVersion;

    [AvaloniaFact]
    public void AfterAnUpdate_ItIsShownOnce_WhenTheMainWindowIsVisible_AndThenRemembered()
    {
        var shown = new List<IReadOnlyList<ChangelogEntry>>();
        var launcher = new WhatsNewLauncher(Profiles("0.1.4"), new Version(0, 2, 0, 0), Log, r => { shown.Add(r); return () => { }; });

        Assert.True(launcher.IsPending);
        Assert.Equal("0.1.4", Saved);                                      // nothing is written down before it was shown

        Assert.False(launcher.TryShow(() => false));                       // the app sits in the tray: it waits
        Assert.Empty(shown);
        Assert.Equal("0.1.4", Saved);

        Assert.True(launcher.TryShow(() => true));
        Assert.Equal("0.2.0", Assert.Single(shown)[0].Version.ToString());
        Assert.Equal("0.2.0", Saved);

        Assert.False(launcher.TryShow(() => true));                        // once only
        Assert.Single(shown);
        Assert.False(launcher.IsPending);
    }

    [AvaloniaFact]
    public void AFirstRun_ShowsNothing_AndWritesTheVersionDown()
    {
        var shown = 0;
        var launcher = new WhatsNewLauncher(Profiles(""), new Version(0, 2, 0), Log, _ => { shown++; return () => { }; });

        Assert.False(launcher.IsPending);
        Assert.False(launcher.TryShow(() => true));
        Assert.Equal(0, shown);
        Assert.Equal("0.2.0", Saved);
    }

    [AvaloniaFact]
    public void TheSameVersion_IsLeftAlone()
    {
        var launcher = new WhatsNewLauncher(Profiles("0.2.0"), new Version(0, 2, 0), Log, _ => () => { });

        Assert.False(launcher.IsPending);
        Assert.Equal("0.2.0", Saved);
    }

    [AvaloniaFact]
    public void TheWindow_ListsTheReleases_AndTheButtonClosesIt()
    {
        var releases = ChangelogParser.Parse(Log);
        var vm = new WhatsNewViewModel(releases);
        var window = new WhatsNewWindow(vm);
        window.Show();

        Assert.Contains("0.2.0", vm.Title);
        Assert.Equal(new[] { "0.2.0 · 2026-12-01", "0.1.4 · 2026-11-15" }, vm.Releases.Select(r => r.Header));
        Assert.Equal("A new thing.", vm.Releases[0].Groups[0].Items[0]);
        Assert.True(window.IsVisible);

        vm.CloseCommand.Execute(null);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void TheWindow_Renders()
    {
        var window = new WhatsNewWindow(new WhatsNewViewModel(ChangelogParser.Parse(Log)));
        Assert.True(File.Exists(Shot.Render(window.Content as Control ?? new TextBlock(), "window_whats_new", 520, 540)));
    }
}
