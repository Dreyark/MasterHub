using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Avalonia.Views.Pages;
using MasterHub.Core.Devices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>T-35: the "Start again after a crash" switch in Settings.</summary>
public sealed class CrashGuardCardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_crash_card_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private ProfileService Profiles() => new(_dir, new SecretProtectionService());

    private CrashReportStore Store() => new(Path.Combine(_dir, "last-crash.json"));

    [AvaloniaFact]
    public void TheSwitch_IsOnByDefault_IsSaved_AndLeavesTheOtherSettingsAlone()
    {
        var profiles = Profiles();
        var other = profiles.GetAppSettings();
        other.StartMinimizedToTray = false;
        other.HoldDurationMs = 777;
        profiles.SaveAppSettings(other);

        var card = new CrashGuardCardViewModel(profiles, Store());
        Assert.True(card.RestartAfterCrash);

        card.RestartAfterCrash = false;

        var saved = Profiles().GetAppSettings();                      // read again from disk
        Assert.False(saved.RestartAfterCrash);
        Assert.False(saved.StartMinimizedToTray);
        Assert.Equal(777, saved.HoldDurationMs);
        Assert.False(CrashGuardSettings.IsRestartEnabled(Path.Combine(_dir, "settings.json")));   // and the guard sees it

        Assert.False(new CrashGuardCardViewModel(Profiles(), Store()).RestartAfterCrash);         // a new card starts from what was saved
    }

    [AvaloniaFact]
    public void LoadingTheCard_IsNotAnEdit_AndTheLastCrashIsShown()
    {
        var profiles = Profiles();
        var store = Store();

        // the app speaks the language of the user (Polish by default), so the test compares with the localised words
        var loc = MasterHub.Core.Localization.LocalizationService.Instance;
        Assert.Equal(loc.GetString("Crash_CardNone", ""), new CrashGuardCardViewModel(profiles, store).LastCrashText);

        store.Save(new CrashReport { TimeUtc = new DateTime(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc) });
        string prefix = loc.GetString("Crash_CardLast", "").Split("{0}")[0];
        Assert.StartsWith(prefix, new CrashGuardCardViewModel(profiles, store).LastCrashText);
        Assert.NotEqual(loc.GetString("Crash_CardNone", ""), new CrashGuardCardViewModel(profiles, store).LastCrashText);
    }

    [AvaloniaFact]
    public void TheCard_Renders()
    {
        var card = new CrashGuardCardViewModel(Profiles(), Store());
        Assert.True(File.Exists(Shot.Render(new CrashGuardCardView { DataContext = card }, "settings_crash_guard_card", 700, 200)));
    }
}
