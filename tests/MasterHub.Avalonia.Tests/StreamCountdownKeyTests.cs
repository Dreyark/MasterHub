using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Profiles;

namespace MasterHub.UiTests;

/// <summary>The keys for a raid and for ads count down while one runs.</summary>
public class StreamCountdownKeyTests
{
    private DateTimeOffset _now = new(2026, 12, 27, 20, 0, 0, TimeSpan.Zero);

    private static KeyAssignmentModel K(DeckActionType action, string parameter = "") => new() { Action = action, ActionParameter = parameter };

    private DeckRig Rig(params KeyAssignmentModel[] keys)
    {
        var rig = new DeckRig();
        rig.Canvas.StreamNow = () => _now;
        rig.Pick(rig.Save("Stream", keys, new[] { K(DeckActionType.TwitchCancelRaid) }));
        return rig;
    }

    private void StartRaid(DeckRig rig, string channel)
    {
        rig.Twitch.Values["LastRaidTargetChannel"] = channel;
        rig.Twitch.Values["Raid"] = new StreamCountdown(_now.AddSeconds(90), 90);
        rig.Twitch.Raise("RaidStarted", new TwitchRaidResult(true, channel, null));
        DeckRig.Pump();
    }

    [AvaloniaFact]
    public void ARaid_CountsDownOnItsKey_AndASecondPressTakesItBack()
    {
        using var rig = Rig(K(DeckActionType.TwitchStartRaid, "#Ann"), K(DeckActionType.TwitchStartRaid, "bob"), K(DeckActionType.TwitchCancelRaid));
        Assert.False(rig.Canvas.IsTimerTickRunning);
        rig.Canvas.ExecuteKeyAction(rig.Key(0));
        Assert.Equal(["StartRaidAsync(#Ann)"], rig.Twitch.Log("StartRaidAsync", "CancelRaidAsync"));

        StartRaid(rig, "ann");
        Assert.Equal(("01:30", 1d, true), (rig.Key(0).CountdownText, rig.Key(0).TimerRing, rig.Key(0).IsActiveToggleState));
        Assert.Equal("01:30", rig.Key(0).DisplaySubtitle);
        Assert.Equal((null, null, false), (rig.Key(1).CountdownText, rig.Key(1).TimerRing, rig.Key(1).IsActiveToggleState));
        Assert.Equal("01:30", rig.Key(2).CountdownText);
        Assert.True(rig.Canvas.IsTimerTickRunning);

        _now += TimeSpan.FromSeconds(45);
        rig.Canvas.OnTimerTick();
        Assert.Equal(("00:45", 0.5), (rig.Key(0).CountdownText, rig.Key(0).TimerRing));
        var picture = (byte[])rig.Deck.Calls.Last(c => c.Name == "SetKeyImage" && Equals(c.Args[0], 0)).Args[1]!;
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mh_shots"));
        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "mh_shots", "raid_key.jpg"), picture);
        int sent = rig.Deck.Calls.Count(c => c.Name == "SetKeyImage");
        rig.Canvas.OnTimerTick();
        Assert.Equal(sent, rig.Deck.Calls.Count(c => c.Name == "SetKeyImage"));   // the same second: nothing to draw

        rig.Canvas.ExecuteKeyAction(rig.Key(0));
        Assert.Single(rig.Twitch.Log("StartRaidAsync"));
        Assert.Single(rig.Twitch.Log("CancelRaidAsync"));
        rig.Twitch.Values["Raid"] = null;
        rig.Twitch.Raise("RaidCancelled", true);
        DeckRig.Pump();
        Assert.Equal((null, null, false), (rig.Key(0).CountdownText, rig.Key(0).TimerRing, rig.Key(0).IsActiveToggleState));
        rig.Canvas.OnTimerTick();
        Assert.False(rig.Canvas.IsTimerTickRunning);   // the clock stands still again
    }

    [AvaloniaFact]
    public void TheCountdown_IsThereAfterAPageChange_AndEndsByItself()
    {
        using var rig = Rig(K(DeckActionType.MediaNext));
        StartRaid(rig, "ann");
        Assert.False(rig.Canvas.IsTimerTickRunning);   // no key shows it

        rig.Canvas.NextPageCommand.Execute(null);
        DeckRig.Pump();
        Assert.Equal(("01:30", true), (rig.Key(0).CountdownText, rig.Key(0).IsActiveToggleState));
        Assert.True(rig.Canvas.IsTimerTickRunning);

        rig.Canvas.PreviousPageCommand.Execute(null);
        DeckRig.Pump();
        Assert.Equal((null, null), (rig.Key(0).CountdownText, rig.Key(0).TimerRing));   // another key is there now

        rig.Canvas.NextPageCommand.Execute(null);
        DeckRig.Pump();
        _now += TimeSpan.FromSeconds(90);
        rig.Canvas.OnTimerTick();
        Assert.Equal((null, false), (rig.Key(0).CountdownText, rig.Key(0).IsActiveToggleState));
        Assert.False(rig.Canvas.IsTimerTickRunning);
    }

    [AvaloniaFact]
    public void Ads_CountDown_EachOnTheKeyOfItsService()
    {
        using var rig = Rig(K(DeckActionType.TwitchRunCommercial, "60"), K(DeckActionType.KickAdBreak, "30"));
        rig.Twitch.Values["Ad"] = new StreamCountdown(_now.AddSeconds(60), 60);
        rig.Twitch.Raise("CommercialStarted", new TwitchCommercialResult(true, 60, 480, null));
        DeckRig.Pump();
        Assert.Equal(("01:00", null), (rig.Key(0).CountdownText, rig.Key(1).CountdownText));

        rig.Kick.Values["Ad"] = new StreamCountdown(_now.AddSeconds(30), 30);
        rig.Kick.Raise("AdStarted");
        DeckRig.Pump();
        Assert.Equal("00:30", rig.Key(1).CountdownText);

        _now += TimeSpan.FromSeconds(31);
        rig.Canvas.OnTimerTick();
        Assert.Equal(("00:29", null), (rig.Key(0).CountdownText, rig.Key(1).CountdownText));
    }
}
