using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Devices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>Pausing the deck from the tray (T-34 #19) and what is left on it after the app has closed (T-35 #5).</summary>
public sealed class DeckPauseUiTests
{
    [AvaloniaFact]
    public void TheTrayEntry_PausesTheDeck_AndFollowsWhenItIsWokenElsewhere()
    {
        var (deck, log) = LiveProxy<IMasterHubDeviceService>.Create();
        log.Values["IsPaused"] = false;
        var menu = new NativeMenu();
        new TrayMenuBuilder(null, null, null, _ => { }, (_, fallback) => fallback, deck: deck).AddTo(menu);
        var item = menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Pause deck");
        Assert.False(item.IsChecked);

        item.Command!.Execute(null);
        DeckRig.Pump();
        Assert.Contains(log.Calls, c => c.Name == "SetPausedAsync" && c.Args[0] is true);

        log.Values["IsPaused"] = true;
        log.Raise("StandbyStateChanged", true);
        Assert.True(item.IsChecked);
        log.Values["IsPaused"] = false;
        log.Raise("StandbyStateChanged", false);
        Assert.False(item.IsChecked);
    }

    [AvaloniaFact]
    public async Task WakingAPausedDeck_TakesItBack()
    {
        var (manager, log) = LiveProxy<IMasterHubManager>.Create();
        log.Values["IsPaused"] = true;
        log.Values["IsStandby"] = true;
        using var service = new MasterHubDeviceService(manager);

        service.ToggleStandby();
        await service.SetPausedAsync(true);

        Assert.True(DeckRig.PumpUntil(() => { lock (log.Calls) return log.Calls.Any(c => c.Name == "ResumeDeck"); }));
        Assert.DoesNotContain(log.Calls, c => c.Name == "WakeUp");
        Assert.Contains(log.Calls, c => c.Name == "PauseDeck");
    }

    [AvaloniaFact]
    public void WhatStaysOnTheDeck_IsSaved_AndTouchesNothingElse()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_exit_" + Guid.NewGuid().ToString("N"));
        try
        {
            var profiles = new ProfileService(dir, new SecretProtectionService());
            var card = new CrashGuardCardViewModel(profiles, new CrashReportStore(Path.Combine(dir, "last-crash.json")));
            Assert.False(card.HandDeckBackOnExit);   // the deck stays dark, as before
            card.HandDeckBackOnExit = true;

            var saved = new ProfileService(dir, new SecretProtectionService()).GetAppSettings();
            Assert.True(saved.HandDeckBackOnExit);
            Assert.True(saved.RestartAfterCrash);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
