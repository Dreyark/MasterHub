using MasterHub.Core.Audio;
using MasterHub.Core.Devices;

namespace MasterHub.Core.Tests;

/// <summary>T-18: the base's edge light says "you are live" while a call app is recording the microphone.</summary>
public class CallDetectionTests
{
    [Theory]
    [InlineData("Zoom", "zoom")]
    [InlineData("Teams.exe", "teams")]
    [InlineData("ms-teams", "ms-teams")]
    [InlineData(@"C:\Users\x\AppData\Local\Discord\app\Discord.exe", "discord")]
    [InlineData("slack", "slack")]
    [InlineData("webexmta", "webexmta")]
    [InlineData("Skype", "skype")]
    [InlineData("chrome", "chrome")]
    [InlineData("MSEDGE.EXE", "msedge")]
    [InlineData("firefox", "firefox")]
    public void ACallAppOrABrowser_IsACall(string process, string expected) =>
        Assert.Equal(expected, CallDetector.Detect(new[] { process }));

    [Theory]
    [InlineData("obs64")]                  // recording the microphone is not a call
    [InlineData("audacity")]
    [InlineData("MasterHub.Avalonia")]
    [InlineData("")]
    public void AnythingElse_IsNotACall(string process) => Assert.Null(CallDetector.Detect(new[] { process }));

    [Fact]
    public void NoOneOnTheMicrophone_IsNoCall_AndTheFirstCallAppWinsAmongOthers()
    {
        Assert.Null(CallDetector.Detect(null));
        Assert.Null(CallDetector.Detect(Array.Empty<string>()));
        Assert.Equal("zoom", CallDetector.Detect(new[] { "obs64", "Zoom", "chrome" }));
    }

    // ── the priority stack ──────────────────────────────────────────────────────────────────

    private static StatusLightSettings On() => new() { Enabled = true };

    [Fact]
    public void InACall_TheEdgeIsRed_AndSaysWhichApp()
    {
        var light = StatusLightResolver.Resolve(new StatusInputs(false, false, false, false, false, CallApp: "zoom"), On())!.Value;

        Assert.Equal(StatusLightResolver.LiveLight.R, light.R);
        Assert.Equal(LedEffect.Static, light.Effect);
        Assert.Equal("in a call (zoom)", light.Reason);
    }

    [Fact]
    public void ACall_IsOnlyShown_WhenItsReactionIsOn_AndWhenTheFeatureIsOn()
    {
        var call = new StatusInputs(false, false, false, false, false, CallApp: "teams");

        Assert.Null(StatusLightResolver.Resolve(call, new StatusLightSettings { Enabled = true, Calls = false }));
        Assert.Null(StatusLightResolver.Resolve(call, new StatusLightSettings { Enabled = false }));
        Assert.True(new StatusLightSettings().Calls);                               // on by default, once the whole feature is on…
        Assert.False(new StatusLightSettings().Enabled);                            // …which it is not by default
    }

    [Fact]
    public void AttentionStillBeatsACall_AndTheOtherLiveReasonsKeepTheirOwnWords()
    {
        var attention = StatusLightResolver.Resolve(new StatusInputs(true, false, false, false, false, CallApp: "zoom"), On())!.Value;
        Assert.Equal(StatusLightResolver.AttentionLight.G, attention.G);            // orange: attention is first

        var obs = StatusLightResolver.Resolve(new StatusInputs(false, false, true, false, false, CallApp: "zoom"), On())!.Value;
        Assert.Equal("OBS is live", obs.Reason);
        var muted = StatusLightResolver.Resolve(new StatusInputs(false, true, false, false, false, CallApp: "zoom"), On())!.Value;
        Assert.Equal("microphone muted", muted.Reason);
    }

    // ── the service ─────────────────────────────────────────────────────────────────────────

    private sealed class FakeAudio : IAudioService
    {
        public List<string> MicUsers { get; } = new();
        public int Reads { get; private set; }
        public IReadOnlyList<string> GetMicrophoneUsers() { Reads++; return MicUsers.ToList(); }

        public float GetMasterPlaybackVolume() => 0;
        public void SetMasterPlaybackVolume(float volume) { }
        public bool ToggleMasterPlaybackMute() => false;
        public bool IsMasterPlaybackMuted() => false;
        public float GetMasterRecordingVolume() => 0;
        public void SetMasterRecordingVolume(float volume) { }
        public bool ToggleMasterRecordingMute() => false;
        public bool IsMasterRecordingMuted() => false;
        public List<AudioSessionItem> GetActiveAudioSessions() => new();
        public void SetProcessVolume(string processName, float volume) { }
        public bool ToggleProcessMute(string processName) => false;
        public bool IsProcessMuted(string processName) => false;
        public void Dispose() { }
    }

    [Fact]
    public void TheService_ReportsTheCall_WhenItStarts_AndLetsGoWhenItEnds()
    {
        var audio = new FakeAudio();
        var settings = On();
        using var service = new DeckStatusLightService(null, null, audio, () => settings);
        var changes = new List<StatusLight?>();
        service.Changed += changes.Add;

        service.Start();
        Assert.Empty(changes);                                                      // nobody on the microphone: nothing to say

        audio.MicUsers.Add("Zoom");
        service.Refresh();
        Assert.Equal("in a call (zoom)", changes.Single()!.Value.Reason);

        service.Refresh();                                                          // same call: no second event
        Assert.Single(changes);

        audio.MicUsers.Clear();
        service.Refresh();
        Assert.Null(changes.Last());                                                // back to the profile's own edge light
    }

    [Fact]
    public void WithTheCallReactionOff_TheMicrophoneIsNotEvenLookedAt()
    {
        var audio = new FakeAudio();
        audio.MicUsers.Add("zoom");
        var settings = new StatusLightSettings { Enabled = true, Calls = false, MicMuted = false };
        using var service = new DeckStatusLightService(null, null, audio, () => settings);

        service.Start();

        Assert.Equal(0, audio.Reads);                                               // no polling, no session list, no cost
        Assert.Null(service.Current);
    }
}
