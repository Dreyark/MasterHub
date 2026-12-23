using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Profiles;

namespace MasterHub.UiTests;

/// <summary>A key looks "on" only when the service says so; a press that changed nothing leaves the failure mark.</summary>
public sealed class ReportedStateUiTests
{
    private static KeyAssignmentModel K(DeckActionType action) => new() { Action = action };

    [AvaloniaTheory]
    [InlineData(DeckActionType.ObsToggleStream)]
    [InlineData(DeckActionType.ObsToggleRecord)]
    [InlineData(DeckActionType.ObsToggleVirtualCam)]
    [InlineData(DeckActionType.ObsStudioModeToggle)]
    [InlineData(DeckActionType.ObsStartStream)]
    [InlineData(DeckActionType.TwitchChatEmoteOnly)]
    [InlineData(DeckActionType.TwitchChatSubOnly)]
    [InlineData(DeckActionType.TwitchChatSlowMode)]
    [InlineData(DeckActionType.KickChatEmoteOnly)]
    [InlineData(DeckActionType.KickChatSubOnly)]
    [InlineData(DeckActionType.KickChatSlowMode)]
    [InlineData(DeckActionType.SpotifyToggleRepeat)]
    public void APressThatDidNothing_IsMarked_AndTheKeyStaysOff(DeckActionType action)
    {
        using var rig = new DeckRig();   // nothing is connected and nothing answers
        rig.Pick(rig.Save("Off", new[] { K(action) }));

        rig.Down(0);

        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LastActionFailed), "no failure mark");
        Assert.False(rig.Key(0).IsActiveToggleState);
    }

    [AvaloniaFact]
    public void TheLookFollowsWhatTheServiceReports()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Live", new[] { K(DeckActionType.ObsToggleStream), K(DeckActionType.TwitchChatSlowMode), K(DeckActionType.KickChatSlowMode) }));
        rig.Obs.Values["IsConnected"] = true;
        rig.Obs.Values["ToggleStreamAsync"] = Task.FromResult(true);

        rig.Down(0);
        Assert.False(rig.Key(0).IsActiveToggleState);   // asked for, not live yet

        rig.Obs.Raise("StreamStateChanged", true);
        rig.Twitch.Values["IsSlowMode"] = true;
        rig.Twitch.Raise("SlowModeStateChanged", true, 30);
        DeckRig.Pump();

        Assert.True(rig.Key(0).IsActiveToggleState);
        Assert.True(rig.Key(1).IsActiveToggleState);
        Assert.False(rig.Key(2).IsActiveToggleState);
        Assert.False(rig.Key(0).LastActionFailed);
    }

    [AvaloniaFact]
    public void AKeyDoesNotInheritTheLookOfTheOneThatWasInItsPlace()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Two", new[] { K(DeckActionType.ObsToggleStream) }, new[] { K(DeckActionType.ObsToggleRecord) }));
        rig.Obs.Values["IsStreaming"] = true;
        rig.Obs.Raise("StreamStateChanged", true);
        DeckRig.Pump();
        Assert.True(rig.Key(0).IsActiveToggleState);

        rig.Canvas.SwitchToPage(1);
        Assert.False(rig.Key(0).IsActiveToggleState);   // streaming, not recording

        rig.Canvas.SwitchToPage(0);
        Assert.True(rig.Key(0).IsActiveToggleState);
    }

    /// <summary>A service that answers after the page changed: the key that is in that place now is left alone.</summary>
    [AvaloniaTheory]
    [InlineData(DeckActionType.HomeAssistantToggle, "ToggleAsync")]
    [InlineData(DeckActionType.HomeAssistantTurnOn, "TurnOnAsync")]
    [InlineData(DeckActionType.TwitchShieldMode, "ToggleShieldModeAsync")]
    [InlineData(DeckActionType.ObsToggleStream, "ConnectAsync")]
    public void ALateAnswer_DoesNotMarkTheKeyThatTookThePlace(DeckActionType action, string call)
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Late", new[] { new KeyAssignmentModel { Action = action, ActionParameter = "light.desk" } }, new[] { K(DeckActionType.MediaNext) }));
        var answer = new TaskCompletionSource<bool>();
        var shield = new TaskCompletionSource<bool?>();
        rig.Home.Values[call] = answer.Task;
        rig.Obs.Values[call] = answer.Task;
        rig.Twitch.Values[call] = shield.Task;

        rig.Down(0);
        rig.Up(0);
        Assert.True(DeckRig.PumpUntil(() => rig.Home.Log(call).Count + rig.Obs.Log(call).Count + rig.Twitch.Log(call).Count == 1), "the service was not asked");
        rig.Canvas.SwitchToPage(1);
        answer.SetResult(action != DeckActionType.ObsToggleStream);   // OBS does not answer in the end
        shield.SetResult(true);
        Thread.Sleep(80);
        DeckRig.Pump();

        Assert.False(rig.Key(0).IsActiveToggleState);
        Assert.False(rig.Key(0).LastActionFailed);
        Assert.Equal(action == DeckActionType.ObsToggleStream ? 1 : 0, rig.Canvas.Notices.Current.Count);   // still said in the window
    }

    [AvaloniaFact]
    public void RepeatThatChanged_IsNoFailure()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Repeat", new[] { K(DeckActionType.SpotifyToggleRepeat) }));
        rig.Spotify.Values["ToggleRepeatAsync"] = Task.FromResult(SpotifyRepeatMode.Context);

        rig.Down(0);
        Thread.Sleep(50);
        DeckRig.Pump();

        Assert.False(rig.Key(0).LastActionFailed);
    }
}
