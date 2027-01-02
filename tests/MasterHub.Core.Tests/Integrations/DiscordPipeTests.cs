using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using MasterHub.Core.Integrations.Discord;
using static MasterHub.Core.Tests.Integrations.ClientTesting;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The whole Discord client against a pipe that plays Discord. The pipe has a name of its own, a running Discord is never touched.</summary>
public sealed class DiscordPipeTests : IDisposable
{
    private readonly string _prefix = "mh-test-discord-" + Guid.NewGuid().ToString("N") + "-";
    private readonly NamedPipeServerStream _pipe;
    private readonly ConcurrentQueue<(DiscordIpcOpcode Opcode, JsonElement Json)> _received = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly DiscordService _discord;
    private string _ready = """{"cmd":"DISPATCH","evt":"READY","data":{"v":1,"user":{"id":"7","username":"ann"}}}""";
    private bool _refuse;
    private bool _mute;
    private double _input = 80, _output = 100;
    private bool _inChannel;

    public DiscordPipeTests()
    {
        _pipe = new NamedPipeServerStream(_prefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _discord = new DiscordService { PipePrefix = _prefix };
        _ = Task.Run(PlayDiscordAsync);
    }

    public void Dispose()
    {
        _discord.Dispose();
        _pipe.Dispose();
    }

    private async Task PlayDiscordAsync()
    {
        try
        {
            await _pipe.WaitForConnectionAsync();
            var header = new byte[DiscordService.FrameHeaderSize];
            while (true)
            {
                await _pipe.ReadExactlyAsync(header);
                Assert.True(DiscordService.TryDecodeFrameHeader(header, out var opcode, out int length));
                var body = new byte[length];
                await _pipe.ReadExactlyAsync(body);
                var json = JsonDocument.Parse(body).RootElement.Clone();
                _received.Enqueue((opcode, json));
                if (opcode == DiscordIpcOpcode.Handshake) await SendAsync(DiscordIpcOpcode.Frame, _ready);
                if (opcode == DiscordIpcOpcode.Frame) await SendAsync(DiscordIpcOpcode.Frame, Answer(json));
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException or InvalidOperationException) { }
    }

    private string Answer(JsonElement request)
    {
        string cmd = request.GetProperty("cmd").GetString()!, nonce = request.GetProperty("nonce").GetString()!;
        if (_refuse) return JsonSerializer.Serialize(new { cmd, nonce, evt = "ERROR", data = new { code = 4006, message = "Not authenticated" } });
        var args = request.GetProperty("args");
        object? data = null;
        switch (cmd)
        {
            case "GET_VOICE_SETTINGS":
            case "SET_VOICE_SETTINGS":
                if (args.TryGetProperty("mute", out var mute)) _mute = mute.GetBoolean();
                if (args.TryGetProperty("input", out var input)) _input = input.GetProperty("volume").GetDouble();
                if (args.TryGetProperty("output", out var output)) _output = output.GetProperty("volume").GetDouble();
                data = new { mute = _mute, deaf = false, input = new { volume = _input }, output = new { volume = _output } };
                break;
            case "SELECT_VOICE_CHANNEL" when args.GetProperty("channel_id").ValueKind == JsonValueKind.String:
                data = new { id = args.GetProperty("channel_id").GetString(), name = "Lobby", guild_id = "111" };
                break;
            case "GET_SELECTED_VOICE_CHANNEL" when _inChannel:
                data = new { id = "222", name = "Lobby", guild_id = "111" };
                break;
            case "AUTHENTICATE":
                data = new { user = new { id = "7", username = "ann" } };
                break;
        }
        return JsonSerializer.Serialize(new { cmd, nonce, evt = (string?)null, data });
    }

    private async Task SendAsync(DiscordIpcOpcode opcode, string json)
    {
        await _write.WaitAsync();
        try { await _pipe.WriteAsync(DiscordService.EncodeFrame(opcode, json)); }
        finally { _write.Release(); }
    }

    [Fact]
    public async Task Connecting_ShakesHands_SignsIn_AndAsksForTheMicrophone()
    {
        _mute = true;
        Assert.True(await _discord.ConnectAsync("123", "token"));

        Assert.Equal(DiscordIpcOpcode.Handshake, _received.First().Opcode);
        Assert.Equal("123", _received.First().Json.GetProperty("client_id").GetString());
        Assert.True(_discord.IsAuthenticated);
        Assert.Equal("ann", _discord.CurrentUsername);
        Assert.True(_discord.IsMuted);
        Assert.Contains(_received, r => r.Json.TryGetProperty("evt", out var evt) && evt.GetString() == "VOICE_SETTINGS_UPDATE");
    }

    [Fact]
    public async Task MuteAndPushToTalk_AreSent_AndDiscordsAnswerCounts()
    {
        await _discord.ConnectAsync();

        Assert.True(await _discord.ToggleMuteAsync());
        Assert.True(_mute && _discord.IsMuted);
        Assert.True(await _discord.SetPushToTalkActiveAsync(true));
        Assert.False(_mute || _discord.IsMuted);
        Assert.True(await _discord.SetPushToTalkActiveAsync(false));
        Assert.True(_mute && _discord.IsMuted);
    }

    [Fact]
    public async Task TheTwoVolumes_AreSetAloneAndWithinDiscordsLimits()
    {
        await _discord.ConnectAsync();

        Assert.True(await _discord.SetVoiceVolumeAsync(microphone: true, 140));
        Assert.True(await _discord.SetVoiceVolumeAsync(microphone: false, 140));
        var settings = await _discord.GetVoiceSettingsAsync();
        Assert.Equal((100d, 140d), (settings!.InputVolume, settings.OutputVolume));
        Assert.False(settings.IsMuted);
        Assert.Contains(_received, r => r.Json.TryGetProperty("args", out var args) && args.GetRawText() == """{"input":{"volume":100}}""");

        _refuse = true;
        Assert.False(await _discord.SetVoiceVolumeAsync(microphone: true, 50));
    }

    [Fact]
    public async Task WhatDiscordRefuses_IsNotASuccess()
    {
        await _discord.ConnectAsync();
        _refuse = true;

        Assert.False(await _discord.SetMuteAsync(true));
        Assert.False(await _discord.SetPushToTalkActiveAsync(true));
        Assert.False(await _discord.SelectVoiceChannelAsync("222"));
        Assert.Null(_discord.CurrentVoiceChannelId);
    }

    [Fact]
    public async Task AVoiceChannel_IsJoinedByItsLink_AndLeft()
    {
        await _discord.ConnectAsync();

        Assert.True(await _discord.SelectVoiceChannelAsync("https://discord.com/channels/111/222"));
        Assert.Equal(("222", "Lobby", "111"), (_discord.CurrentVoiceChannelId, _discord.CurrentVoiceChannelName, _discord.CurrentGuildId));

        Assert.True(await _discord.LeaveVoiceChannelAsync());
        Assert.Null(_discord.CurrentVoiceChannelId);
    }

    [Fact]
    public async Task TheChannelTheUserIsIn_IsKnownFromTheStart_AndFollowed()
    {
        _inChannel = true;
        await _discord.ConnectAsync("123", "token");
        Assert.Equal(("222", "Lobby"), (_discord.CurrentVoiceChannelId, _discord.CurrentVoiceChannelName));
        Assert.Contains(_received, r => r.Json.TryGetProperty("evt", out var evt) && evt.GetString() == "VOICE_CHANNEL_SELECT");

        await SendAsync(DiscordIpcOpcode.Frame, """{"cmd":"DISPATCH","evt":"VOICE_CHANNEL_SELECT","data":{"channel_id":"333","guild_id":"111"}}""");
        Until(() => _discord.CurrentVoiceChannelId == "333", "the change never came");
        Assert.Null(_discord.CurrentVoiceChannelName);   // not the name of the channel before

        await SendAsync(DiscordIpcOpcode.Frame, """{"cmd":"DISPATCH","evt":"VOICE_CHANNEL_SELECT","data":{"channel_id":null,"guild_id":null}}""");
        Until(() => _discord.CurrentVoiceChannelId == null, "still in the channel");
    }

    [Fact]
    public async Task DiscordTalksFirst_APingIsAnswered_AChangeShows_AndClosingIsNoticed()
    {
        await _discord.ConnectAsync();

        await SendAsync(DiscordIpcOpcode.Ping, """{"n":5}""");
        Until(() => _received.Any(r => r.Opcode == DiscordIpcOpcode.Pong && r.Json.GetProperty("n").GetInt32() == 5), "no pong");

        await SendAsync(DiscordIpcOpcode.Frame, """{"cmd":"DISPATCH","evt":"VOICE_SETTINGS_UPDATE","data":{"mute":false,"deaf":true}}""");
        Until(() => _discord.IsDeafened, "the change never came");
        Assert.True(_discord.IsMuted);   // who hears nothing is muted as well

        await SendAsync(DiscordIpcOpcode.Close, """{"code":1000}""");
        Until(() => !_discord.IsConnected, "still connected");
    }

    [Fact]
    public async Task AHandshakeThatDiscordRefuses_IsNotAConnection()
    {
        _ready = """{"cmd":"DISPATCH","evt":"ERROR","data":{"code":4000,"message":"Invalid Client ID"}}""";
        Assert.False(await _discord.ConnectAsync("wrong"));
        Assert.False(_discord.IsConnected);
    }
}
