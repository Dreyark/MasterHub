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
    [InlineData(DeckActionType.ObsReplayToggle)]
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
        rig.Pick(rig.Save("Live", new[] { new KeyAssignmentModel { Action = DeckActionType.ObsToggleStream, CustomTitle = "On air" }, K(DeckActionType.TwitchChatSlowMode), K(DeckActionType.KickChatSlowMode) }));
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
        Assert.Equal("On air", rig.Key(0).DisplayTitle);   // no text of its own for "on": the key keeps its name in the window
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

    private static KeyAssignmentModel K(DeckActionType action, string parameter) => new() { Action = action, ActionParameter = parameter };

    [AvaloniaFact]
    public void ScenesReplayAndMutes_AreRightAfterAPageChange()
    {
        using var rig = new DeckRig();
        rig.Obs.Values["CurrentProgramSceneName"] = "Game";
        rig.Obs.Values["IsReplayBufferActive"] = true;
        rig.Obs.Values["IsRecordPaused"] = true;
        foreach (string on in new[] { "IsConnected", "IsAuthenticated", "IsMuted" }) rig.Discord.Values[on] = true;
        rig.Discord.Values["CurrentVoiceChannelId"] = "222";

        rig.Pick(rig.Save("States", new[]
        {
            K(DeckActionType.ObsSceneSwitch, "game"), K(DeckActionType.ObsSceneSwitch, "Pause"), K(DeckActionType.ObsReplayToggle), K(DeckActionType.ObsPauseRecord),
            K(DeckActionType.DiscordMuteToggle), K(DeckActionType.DiscordDeafenToggle), K(DeckActionType.DiscordJoinVoiceChannel, "https://discord.com/channels/111/222"),
            K(DeckActionType.DiscordJoinVoiceChannel, "333"), K(DeckActionType.DiscordLeaveVoiceChannel)
        }, new[] { K(DeckActionType.HotkeySwitch, "Ctrl+1|Ctrl+2") }));

        bool[] Shown() => Enumerable.Range(0, 9).Select(i => rig.Key(i).IsActiveToggleState).ToArray();
        bool[] expected = [true, false, true, true, true, false, true, false, true];
        Assert.Equal(expected, Shown());

        rig.Canvas.SwitchToPage(1);
        Assert.False(rig.Key(0).IsActiveToggleState);   // a key that reports nothing does not take over the look either
        rig.Canvas.SwitchToPage(0);
        Assert.Equal(expected, Shown());

        rig.Discord.Values["CurrentVoiceChannelId"] = "333";
        rig.Discord.Raise("VoiceChannelChanged", "333", "111");
        rig.Obs.Values["IsReplayBufferActive"] = false;
        rig.Obs.Raise("ReplayBufferStateChanged", false);
        DeckRig.Pump();
        Assert.Equal([true, false, false, true, true, false, false, true, true], Shown());
    }

    /// <summary>Templates, the API and MCP write only the parameter of a scene key; a change from there also has to win over the older field.</summary>
    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData("Old scene")]
    public void ASceneKeyFromOutside_KeepsItsScene(string? olderField)
    {
        using var rig = new DeckRig();
        rig.Obs.Values["IsConnected"] = true;
        rig.Pick(rig.Save("Scenes", new[] { new KeyAssignmentModel { Action = DeckActionType.ObsSceneSwitch, ActionParameter = "Game", ObsSceneName = olderField } }));

        rig.Down(0);

        Assert.True(DeckRig.PumpUntil(() => rig.Obs.Log("SetCurrentProgramSceneAsync").Count == 1));
        Assert.Equal(["SetCurrentProgramSceneAsync(Game)"], rig.Obs.Log("SetCurrentProgramSceneAsync"));
    }

    [AvaloniaFact]
    public void KeysOfAnObsSource_ShowWhetherItIsOn_AndFollowObs()
    {
        static object? Json(string text) => Task.FromResult<System.Text.Json.JsonElement?>(System.Text.Json.JsonDocument.Parse(text).RootElement.Clone());
        using var rig = new DeckRig();
        rig.Obs.Values["IsConnected"] = true;
        rig.Obs.Values["GetCurrentProgramSceneAsync"] = Task.FromResult<string?>("Game");
        rig.Obs.Values["SendRequestAsync"] = Json("""{"inputMuted":true,"sceneItemId":7,"sceneItemEnabled":false,"filterEnabled":true}""");
        rig.Pick(rig.Save("Sources", new[]
        {
            K(DeckActionType.ObsSourceMute, "Mic"), K(DeckActionType.ObsSourceVisibility, "Camera"), K(DeckActionType.ObsFilterToggle, "Camera|Blur"), K(DeckActionType.ObsSourceMute, "")
        }, new[] { K(DeckActionType.MediaNext) }));
        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).IsActiveToggleState && rig.Key(2).IsActiveToggleState));
        Assert.False(rig.Key(1).IsActiveToggleState || rig.Key(3).IsActiveToggleState);

        rig.Obs.Values["SendRequestAsync"] = Json("""{"inputMuted":false,"sceneItemId":7,"sceneItemEnabled":true,"filterEnabled":true}""");
        rig.Obs.Raise("EventReceived", "InputMuteStateChanged", default(System.Text.Json.JsonElement));
        Assert.True(DeckRig.PumpUntil(() => !rig.Key(0).IsActiveToggleState && rig.Key(1).IsActiveToggleState));

        rig.Canvas.SwitchToPage(1);
        DeckRig.Pump();
        rig.Obs.Clear();
        rig.Obs.Raise("EventReceived", "InputMuteStateChanged", default(System.Text.Json.JsonElement));
        DeckRig.Pump();
        Assert.Empty(rig.Obs.Log("SendRequestAsync"));   // no such key on this page: OBS is left alone

        rig.Canvas.SwitchToPage(0);
        rig.Obs.Values["IsConnected"] = false;
        rig.Obs.Raise("ConnectionStateChanged", false);
        Assert.True(DeckRig.PumpUntil(() => !rig.Key(1).IsActiveToggleState && !rig.Key(2).IsActiveToggleState));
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
