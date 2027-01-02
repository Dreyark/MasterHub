using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using MasterHub.Core.Integrations.Twitch;
using static MasterHub.Core.Tests.Integrations.ClientTesting;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The chat of Twitch (IRC over a web socket) against a server of our own.</summary>
public sealed class TwitchChatTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<string> _received = new();
    private readonly TwitchService _twitch = new(new HttpClient(new RecordingHandler(_ => (HttpStatusCode.NotFound, "{}"))));
    private MockServer _server = null!;
    private volatile WebSocket? _socket;
    private string _joinAnswer = ":bot!bot@bot.tmi.twitch.tv JOIN #streamer\r\n@emote-only=1;room-id=1;slow=20;subs-only=0 :tmi.twitch.tv ROOMSTATE #streamer\r\n";

    public async Task InitializeAsync()
    {
        _server = await SocketServerAsync(async (socket, _) =>
        {
            _socket = socket;
            while (await ReceiveTextAsync(socket) is { } text)
            {
                _received.Enqueue(text.TrimEnd());
                if (text.StartsWith("JOIN", StringComparison.Ordinal) && _joinAnswer.Length > 0) await SendTextAsync(socket, _joinAnswer);
            }
        });
        _twitch.ChatAddress = new Uri($"ws://{MockServer.Host}:{_server.Port}/");
    }

    public async Task DisposeAsync()
    {
        await _twitch.DisposeAsync();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Connecting_SignsIn_Joins_AndReadsTheRoom()
    {
        Assert.True(await _twitch.ConnectAsync("#Streamer", "secret", "Bot"));

        Assert.Equal(new[] { "PASS oauth:secret", "NICK bot", "CAP REQ :twitch.tv/commands twitch.tv/tags", "JOIN #streamer" }, _received.ToArray());
        Until(() => _twitch.IsSlowMode, "no room state");
        Assert.True(_twitch.IsEmoteOnly);
        Assert.False(_twitch.IsSubOnly);
        Assert.Equal(20, _twitch.SlowModeDurationSeconds);
    }

    [Fact]
    public async Task FollowersOnly_IsReadFromTheRoom()
    {
        await _twitch.ConnectAsync("streamer", "secret");
        Assert.False(_twitch.IsFollowersOnly);

        foreach (var (line, on) in new[]
        {
            ("@followers-only=0;room-id=1 :tmi.twitch.tv ROOMSTATE #streamer", true), ("@followers-only=-1;room-id=1 :tmi.twitch.tv ROOMSTATE #streamer", false),
            ("@msg-id=followers_on_zero :tmi.twitch.tv NOTICE #streamer :On.", true), ("@msg-id=followers_off :tmi.twitch.tv NOTICE #streamer :Off.", false)
        })
        {
            await SendTextAsync(_socket!, line + "\r\n");
            Until(() => _twitch.IsFollowersOnly == on, line);
        }
    }

    [Fact]
    public async Task ARefusedLogin_IsNotAConnection()
    {
        _joinAnswer = ":tmi.twitch.tv NOTICE * :Login authentication failed\r\n";   // Twitch leaves the socket open for a moment

        Assert.False(await _twitch.ConnectAsync("streamer", "expired"));
        Assert.False(_twitch.IsConnected);
    }

    [Fact]
    public async Task APing_IsAnswered()
    {
        await _twitch.ConnectAsync("streamer", "secret");
        await SendTextAsync(_socket!, "PING :tmi.twitch.tv\r\n");
        Until(() => _received.Contains("PONG :tmi.twitch.tv"), "no answer");
    }

    [Fact]
    public async Task AMessage_HasItsSenderAndItsWholeText_WithAndWithoutTags()
    {
        var messages = new ConcurrentQueue<(string From, string Text)>();
        _twitch.MessageReceived += (from, text) => messages.Enqueue((from, text));
        await _twitch.ConnectAsync("streamer", "secret");

        await SendTextAsync(_socket!, "@badges=;emotes=25:0-4;id=1 :ann!ann@ann.tmi.twitch.tv PRIVMSG #streamer :Kappa look: a:b :)\r\n:bob!bob@bob.tmi.twitch.tv PRIVMSG #streamer :hi\r\n");

        Until(() => messages.Count == 2, "no messages");
        Assert.Equal(new[] { ("ann", "Kappa look: a:b :)"), ("bob", "hi") }, messages.ToArray());
        Assert.True(_twitch.IsEmoteOnly);
    }

    [Fact]
    public async Task ALostChat_IsNoticed_AndCanBeJoinedAgain()
    {
        await _twitch.ConnectAsync("streamer", "secret");
        await _socket!.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
        Until(() => !_twitch.IsConnected, "still connected");

        Assert.True(await _twitch.ConnectAsync("streamer", "secret"));
    }
}
