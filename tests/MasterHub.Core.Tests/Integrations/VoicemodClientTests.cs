using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Profiles;
using MasterHub.Core.SystemControl;
using static MasterHub.Core.Tests.Integrations.ClientTesting;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The Voicemod client against a server that speaks Voicemod's Control API.</summary>
public sealed class VoicemodClientTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<JsonElement> _received = new();
    private MockServer _server = null!;
    private VoicemodService _voicemod = null!;
    private volatile WebSocket? _socket;
    private int _code = 200;

    public async Task InitializeAsync()
    {
        _server = await SocketServerAsync(async (socket, path) =>
        {
            Assert.StartsWith("/v1", path);
            _socket = socket;
            while (await ReceiveTextAsync(socket) is { } text)
            {
                var message = JsonDocument.Parse(text).RootElement.Clone();
                _received.Enqueue(message);
                if (Reply(message.GetProperty("action").GetString()!) is { } reply) await SendTextAsync(socket, reply);
            }
        });
        var (profiles, control) = Stub<IProfileService>.New();
        control.On("GetVoicemodSettings", _ => new VoicemodSettingsModel { Host = MockServer.Host, Port = _server.Port, AutoConnect = false, FallbackToDesktopHotkeys = false });
        _voicemod = new VoicemodService(profiles, Stub<ISystemControlService>.New().Service);
    }

    public async Task DisposeAsync()
    {
        _voicemod.Dispose();
        await _server.DisposeAsync();
    }

    private string? Reply(string action) => action switch
    {
        "registerClient" => JsonSerializer.Serialize(new { action, payload = new { status = new { code = _code, description = "said the server" } } }),
        "getVoiceChangerStatus" => """{"actionType":"toggleVoiceChanger","actionObject":{"value":true}}""",
        "getMuteMicStatus" => """{"actionType":"toggleMuteMic","actionObject":{"value":true}}""",
        "getVoices" => """{"actionType":"getVoices","actionObject":{"currentVoice":"robot","voices":[{"id":"robot","friendlyName":"Robot"},{"id":"cave","friendlyName":"Cave","favorited":true}]}}""",
        "getMemes" => """{"actionType":"getMemes","actionObject":{"listOfMemes":[{"FileName":"a1.wav","Name":"Applause","Type":"PlayRestart","IsCore":true}]}}""",
        _ => null
    };

    private JsonElement Last(string action)
    {
        Until(() => _received.Any(m => m.GetProperty("action").GetString() == action), $"{action} never came");
        return _received.Last(m => m.GetProperty("action").GetString() == action).GetProperty("payload");
    }

    [Fact]
    public async Task Connecting_RegistersFirst_ThenLearnsVoicesSoundsAndState()
    {
        var (ok, message) = await _voicemod.ConnectAsync();

        Assert.True(ok, message);
        Assert.Equal("registerClient", _received.First().GetProperty("action").GetString());
        Until(() => _voicemod.AvailableSounds.Any(s => s.Name == "Applause"), "no sounds");
        Assert.Equal(new[] { "Robot", "Cave" }, _voicemod.AvailableVoices.Select(v => v.Name));
        Assert.Equal("Robot", _voicemod.CurrentVoiceName);
        Assert.True(_voicemod.IsVoiceChangerEnabled);
        Assert.True(_voicemod.IsMicMuted);
    }

    [Fact]
    public async Task ARefusedKey_IsNotAConnection()
    {
        _code = 401;
        var (ok, message) = await _voicemod.ConnectAsync();

        Assert.False(ok);
        Assert.Contains("401", message);
        Assert.False(_voicemod.IsConnected);
        Assert.False(await _voicemod.ToggleVoiceChangerAsync());
    }

    [Fact]
    public async Task VoicesAndSounds_AreSentById_AlsoWhenTheKeyHasTheirName()
    {
        await _voicemod.ConnectAsync();
        Until(() => _voicemod.AvailableSounds.Any(s => s.Name == "Applause"), "no sounds");

        Assert.True(await _voicemod.SelectVoiceAsync("cave"));
        Assert.Equal("cave", Last("loadVoice").GetProperty("voiceID").GetString());
        Assert.Equal("Cave", _voicemod.CurrentVoiceName);

        Assert.True(await _voicemod.PlaySoundAsync("applause"));
        Assert.Equal("a1.wav", Last("playMeme").GetProperty("FileName").GetString());
    }

    [Fact]
    public async Task WhatIsSwitchedInVoicemod_ShowsHere_AndAClosedVoicemodIsNoticed()
    {
        await _voicemod.ConnectAsync();
        Until(() => _voicemod.IsVoiceChangerEnabled, "no state");

        await SendTextAsync(_socket!, """{"action":"voiceChangerDisabledEvent","payload":{}}""");
        await SendTextAsync(_socket!, """{"action":"hearMyVoiceEnabledEvent","payload":{}}""");
        await SendTextAsync(_socket!, "this is not JSON");
        await SendTextAsync(_socket!, """{"action":"voiceChangedEvent","payload":{"voiceID":"cave"}}""");
        Until(() => _voicemod.CurrentVoiceId == "cave", "the voice did not change");
        Assert.False(_voicemod.IsVoiceChangerEnabled);
        Assert.True(_voicemod.IsHearMyVoiceEnabled);

        await _socket!.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        Until(() => !_voicemod.IsConnected, "still connected");
        Assert.False(await _voicemod.ToggleMuteMicAsync());
    }

    [Fact]
    public async Task ConnectingAgain_StaysConnected()
    {
        for (int i = 0; i < 5; i++) Assert.True((await _voicemod.ConnectAsync()).Success);
        await Task.Delay(200);
        Assert.True(_voicemod.IsConnected);   // the end of the first connection must not end the last one
    }
}
