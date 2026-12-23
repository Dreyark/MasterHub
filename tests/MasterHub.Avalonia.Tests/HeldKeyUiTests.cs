using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Models;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Timers;
using SkiaSharp;

namespace MasterHub.UiTests;

/// <summary>A key that is held belongs to what it was when it went down, also when the page or the profile changes under the finger.</summary>
public sealed class HeldKeyUiTests
{
    private static KeyAssignmentModel K(DeckActionType action, string parameter = "") => new() { Action = action, ActionParameter = parameter };

    private static KeyAssignmentModel Plugin(string action, string plugin = "com.test.clock") => new()
        { Action = DeckActionType.StreamDeckPluginAction, StreamDeckPluginUuid = plugin, StreamDeckActionUuid = action, StreamDeckSettingsJson = "{}" };

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void PushToTalk_EndsWhenTheKeyGoesAway(bool otherProfile)
    {
        using var rig = new DeckRig();
        var talk = rig.Save("Talk", new[] { K(DeckActionType.DiscordPushToTalk) }, new[] { K(DeckActionType.MediaNext) });
        var other = rig.Save("Other", new[] { K(DeckActionType.MediaNext) });
        rig.Pick(talk);

        rig.Down(0);
        Assert.Equal(new[] { "SetPushToTalkActiveAsync(True)" }, rig.Discord.Log("SetPushToTalkActiveAsync"));

        if (otherProfile) rig.Pick(other); else rig.Canvas.SwitchToPage(1);
        DeckRig.Pump();
        Assert.Equal(new[] { "SetPushToTalkActiveAsync(True)", "SetPushToTalkActiveAsync(False)" }, rig.Discord.Log("SetPushToTalkActiveAsync"));

        rig.Up(0);   // the finger leaves the key that took the place
        Assert.Equal(2, rig.Discord.Log("SetPushToTalkActiveAsync").Count);
        Assert.Empty(rig.System.Log("NextTrack"));

        rig.Down(0);
        Assert.Single(rig.System.Log("NextTrack"));   // and the next press is an ordinary one
    }

    [AvaloniaFact]
    public void TheMicrophone_IsMutedAgain_WhenThePageChangesWhileTalking()
    {
        using var rig = new DeckRig();
        var key = K(DeckActionType.MicMute);
        key.MutePressMode = MutePressMode.PushToTalk;
        rig.Pick(rig.Save("Mic", new[] { key }, new[] { K(DeckActionType.MediaNext) }));

        rig.Audio.Values["IsMasterRecordingMuted"] = true;
        rig.Down(0);
        Assert.Single(rig.Audio.Log("ToggleMasterRecordingMute"));   // on the air

        rig.Audio.Values["IsMasterRecordingMuted"] = false;
        rig.Canvas.SwitchToPage(1);
        Assert.Equal(2, rig.Audio.Log("ToggleMasterRecordingMute").Count);

        rig.Audio.Values["IsMasterRecordingMuted"] = true;
        rig.Up(0);
        Assert.Equal(2, rig.Audio.Log("ToggleMasterRecordingMute").Count);
    }

    [AvaloniaFact]
    public void APluginKey_GetsOnePressAndItsOwnRelease()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Plugins", new[] { Plugin("com.test.clock.a") }, new[] { Plugin("com.test.radio.b", "com.test.radio") }));

        rig.Down(0);
        rig.Up(0);
        Assert.Equal(new[] { "SendKeyDownAsync(0, com.test.clock, com.test.clock.a, {})", "SendKeyUpAsync(0, com.test.clock, com.test.clock.a, {})" },
            rig.Plugins.Log("SendKeyDownAsync", "SendKeyUpAsync"));

        rig.Plugins.Clear();
        rig.Down(0);
        rig.Canvas.SwitchToPage(1);
        rig.Up(0);
        Assert.Equal(new[] { "SendKeyDownAsync(0, com.test.clock, com.test.clock.a, {})", "SendKeyUpAsync(0, com.test.clock, com.test.clock.a, {})" },
            rig.Plugins.Log("SendKeyDownAsync", "SendKeyUpAsync"));   // not a release for the radio, which was never pressed
    }

    [AvaloniaFact]
    public void AKeyThatOpensThePage_DoesNotRunWhatLiesUnderTheFingerThere()
    {
        using var rig = new DeckRig();
        var onRelease = K(DeckActionType.MediaNext);
        onRelease.PressMode = KeyPressMode.OnRelease;
        rig.Pick(rig.Save("Pages", new[] { K(DeckActionType.NextPage) }, new[] { onRelease }));

        rig.Down(0);
        Assert.Equal(1, rig.Canvas.CurrentPageIndex);
        rig.Up(0);
        Assert.Empty(rig.System.Log("NextTrack"));

        rig.Down(0);
        rig.Up(0);
        Assert.Single(rig.System.Log("NextTrack"));
    }

    [AvaloniaFact]
    public void ATimerKey_IsResetByHoldingIt_WithoutAnySetUp()
    {
        var now = TimeSpan.Zero;
        long ms = 0;
        var timers = new TimerService(() => now);
        using var engine = new KeyInteractionEngine(() => ms) { HoldDurationMs = 30 };
        using var rig = new DeckRig(engine, timers);
        rig.Pick(rig.Save("Timer", new[] { new KeyAssignmentModel { Action = DeckActionType.TimerCountdown, Timer = new TimerSettings { TotalSeconds = 60 } } }));

        rig.Down(0);
        ms += 10;
        rig.Up(0);
        ms += 5000;   // too late for a double press: it was a tap
        Assert.True(DeckRig.PumpUntil(() => timers.Active.Count == 1), "the tap did not start the timer");

        rig.Down(0);
        ms += 5000;
        Assert.True(DeckRig.PumpUntil(() => timers.Active.Count == 0), "holding the key did not reset the timer");
        rig.Up(0);
    }

    // ── what a plugin shows on its key ──────────────────────────────────────────────────────

    [AvaloniaFact]
    public void ThePluginsTitle_IsShown_ButNeverReplacesOrSavesOverTheUsers()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Titles", new[] { Plugin("com.test.clock.a"), Plugin("com.test.clock.b") }));
        rig.Key(1).CurrentEditTitle = "Mine";

        rig.Plugins.Raise("KeyTitleUpdated", 0, "12:34");
        rig.Plugins.Raise("KeyTitleUpdated", 1, "12:34");
        DeckRig.Pump();

        Assert.Equal("12:34", rig.Key(0).LabelTitle);
        Assert.Equal("Mine", rig.Key(1).LabelTitle);
        var saved = rig.Canvas.BuildKeyAssignments();
        Assert.True(string.IsNullOrEmpty(saved[0].CustomTitle));
        Assert.Equal("Mine", saved[1].CustomTitle);
        Assert.True(saved[1].TitleTypedByUser);

        // and it is still the user's after a restart
        rig.Canvas.SaveCurrentStateToActiveProfile();
        rig.Canvas.ApplyProfile(rig.Profiles.GetActiveProfile(), saveCurrent: false);
        rig.Plugins.Raise("KeyTitleUpdated", 1, "12:35");
        DeckRig.Pump();
        Assert.Equal("Mine", rig.Key(1).LabelTitle);

        rig.Key(1).CurrentEditTitle = "";   // cleared: the plugin's title is back
        Assert.Equal("12:35", rig.Key(1).LabelTitle);
    }

    [AvaloniaFact]
    public void WhatAPluginShowedOnOnePage_DoesNotAppearInTheSamePlaceOnAnother()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Pages", new[] { Plugin("com.test.clock.a") }, new[] { Plugin("com.test.clock.a") }));
        rig.Plugins.Raise("KeyTitleUpdated", 0, "first");
        rig.Plugins.Raise("KeyStateUpdated", 0, 1);
        DeckRig.Pump();
        Assert.Equal("first", rig.Key(0).PluginTitle);

        rig.Plugins.Raise("KeySettingsUpdated", 0, "{\"late\":1}");   // on its way while the page changes
        rig.Canvas.SwitchToPage(1);
        DeckRig.Pump();

        Assert.Null(rig.Key(0).PluginTitle);
        Assert.False(rig.Key(0).IsActiveToggleState);
        Assert.Equal("{}", rig.Key(0).StreamDeckSettingsJson);
    }

    // ── turning the deck ────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void TurningTheDeck_SendsThePictureOfEveryKeyAgain()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Turn", new[] { K(DeckActionType.MediaNext) }));
        rig.Deck.Clear();

        rig.Deck.Raise("EffectiveRotationChanged", DeckRotationAngle.Deg90);

        Assert.True(DeckRig.PumpUntil(() => rig.Deck.Calls.Where(c => c.Name == "SetKeyImage").Select(c => (int)c.Args[0]!).Distinct().Count() == 15),
            string.Join(", ", rig.Deck.Calls.Select(c => c.Name).Distinct()));
        Assert.Equal((3, 5), (rig.Canvas.KeypadColumns, rig.Canvas.KeypadRows));
    }

    [AvaloniaFact]
    public void OnAnUprightDeck_TheWallpaperIsDrawnUpright()
    {
        using var rig = new DeckRig();
        string path = Path.Combine(Path.GetTempPath(), "mh_wall_" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = new SKBitmap(480, 272))
            {
                bitmap.Erase(new SKColor(20, 60, 200));
                using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(path, data.ToArray());
            }
            rig.Deck.Raise("EffectiveRotationChanged", DeckRotationAngle.Deg270);
            DeckRig.Pump();

            rig.Canvas.WallpaperMode = DeckWallpaperMode.PanoramicDeck;
            rig.Canvas.PanoramicWallpaperPath = path;
            rig.Canvas.SyncPanoramicWallpaperStateToKeys();
            rig.Canvas.RestartPanorama();

            using var panel = SKBitmap.Decode((byte[])rig.Deck.Calls.Last(c => c.Name == "SetPanoramicWallpaper").Args[0]!);
            Assert.Equal((272, 480), (panel.Width, panel.Height));
        }
        finally
        {
            PanoramaMedia.ClearCache();
            try { File.Delete(path); } catch { }
        }
    }
}
