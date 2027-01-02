using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;

namespace MasterHub.UiTests;

/// <summary>The volumes of Discord and Spotify on a fader, a knob and a roller. Neither program is involved.</summary>
public sealed class DiscordVolumeTests
{
    private static DeckRig SignedIn(double input, double output)
    {
        var rig = new DeckRig();
        rig.Discord.Values["IsConnected"] = true;
        rig.Discord.Values["IsAuthenticated"] = true;
        rig.Discord.Values["GetVoiceSettingsAsync"] = Task.FromResult<DiscordVoiceSettings?>(new(false, false, input, output));
        rig.Discord.Values["SetVoiceVolumeAsync"] = Task.FromResult(true);
        return rig;
    }

    private static List<string> Sent(DeckRig rig) => rig.Discord.Log("SetVoiceVolumeAsync");

    [AvaloniaFact]
    public void AFader_SetsTheVolume()
    {
        using var rig = SignedIn(80, 100);
        rig.Canvas.Sliders[1].SetTarget(AudioTargetType.DiscordMicVolume, "", "Discord");
        Assert.False(rig.Canvas.Sliders[1].NeedsTargetName);

        for (int percent = 10; percent <= 60; percent++) rig.Canvas.OnSliderValueChanged(1, 0, percent);

        Assert.True(DeckRig.PumpUntil(() => Sent(rig).LastOrDefault() == "SetVoiceVolumeAsync(True, 60)"), string.Join('|', Sent(rig)));
        Assert.Empty(rig.Canvas.Notices.Current);
    }

    [AvaloniaTheory]
    [InlineData(80, 3, "SetVoiceVolumeAsync(False, 86)")]
    [InlineData(99, 3, "SetVoiceVolumeAsync(False, 100)")]
    [InlineData(150, -1, "SetVoiceVolumeAsync(False, 148)")]   // louder than normal in Discord: down step by step, not at once to 100
    [InlineData(1, -4, "SetVoiceVolumeAsync(False, 0)")]
    public void ATurn_StartsWhereDiscordIs(double now, int steps, string sent)
    {
        using var rig = SignedIn(50, now);
        rig.Canvas.Knobs[0].RotateAction = RollerActionType.DiscordVolume;

        rig.Canvas.OnKnobRotated(0, steps);

        Assert.True(DeckRig.PumpUntil(() => Sent(rig).Count > 0), "nothing was sent");
        Assert.Equal(sent, Assert.Single(Sent(rig)));
    }

    [AvaloniaFact]
    public void TurningUp_NeverPullsALouderVolumeDown()
    {
        using var rig = SignedIn(50, 150);
        rig.Canvas.Rollers[0].AssignedAction = RollerActionType.DiscordVolume;

        rig.Canvas.OnRollerRotated(0, 1);

        Assert.True(DeckRig.PumpUntil(() => rig.Discord.Log("GetVoiceSettingsAsync").Count > 0));
        DeckRig.Pump();
        Assert.Empty(Sent(rig));
        Assert.Empty(rig.Canvas.Notices.Current);
    }

    [AvaloniaFact]
    public void SpotifysVolume_GoesOnAFaderAndAKnob_AndARefusalIsShown()
    {
        using var rig = new DeckRig();
        rig.Canvas.Sliders[0].SetTarget(AudioTargetType.SpotifyVolume, "", "Spotify");
        rig.Canvas.Knobs[0].RotateAction = RollerActionType.SpotifyVolume;
        rig.Spotify.Values["SetVolumeAsync"] = Task.FromResult(ActionResult.Ok);
        rig.Spotify.Values["StepVolumeAsync"] = Task.FromResult((ActionResult.Ok, 44));

        rig.Canvas.OnSliderValueChanged(0, 0, 30);
        rig.Canvas.OnKnobRotated(0, 2);
        Assert.True(DeckRig.PumpUntil(() => rig.Spotify.Log("SetVolumeAsync", "StepVolumeAsync").Count == 2));
        Assert.Equal(["SetVolumeAsync(30)", "StepVolumeAsync(4)"], rig.Spotify.Log("SetVolumeAsync", "StepVolumeAsync").Order());
        Assert.Empty(rig.Canvas.Notices.Current);

        rig.Spotify.Values["SetVolumeAsync"] = Task.FromResult(ActionResult.Failed("no Premium"));
        rig.Canvas.OnSliderValueChanged(0, 30, 50);
        Assert.True(DeckRig.PumpUntil(() => rig.Canvas.Notices.Current.Count > 0), "no notice");
        Assert.Equal("Spotify: no Premium", Assert.Single(rig.Canvas.Notices.Current).Text);
    }

    [AvaloniaFact]
    public void WithoutASignIn_OneNoticeSaysWhatToDo()
    {
        using var rig = new DeckRig();
        rig.Canvas.Sliders[0].SetTarget(AudioTargetType.DiscordVolume, "", "Discord");
        rig.Canvas.Knobs[0].RotateAction = RollerActionType.DiscordMicVolume;

        rig.Canvas.OnSliderValueChanged(0, 0, 40);
        for (int i = 0; i < 10; i++) rig.Canvas.OnKnobRotated(0, 1);

        Assert.True(DeckRig.PumpUntil(() => rig.Canvas.Notices.Current.Count > 0), "no notice");
        Assert.Contains("Discord", Assert.Single(rig.Canvas.Notices.Current).Text);
        Assert.Empty(Sent(rig));
    }
}
