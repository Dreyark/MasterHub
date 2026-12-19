using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MasterHub.Cli;
using MasterHub.Cli.Mcp;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Devices;
using MasterHub.Core.Overlay;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>T-19: the layers on the dial (status, notification, value, question), their routes and their pictures.</summary>
public sealed class DeckOverlayTests
{
    /// <summary>A clock that only moves when the test says so.</summary>
    private sealed class FakeTime : TimeProvider
    {
        private readonly List<FakeTimer> _timers = new();
        private DateTimeOffset _now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state);
            _timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(double seconds)
        {
            _now += TimeSpan.FromSeconds(seconds);
            foreach (var timer in _timers.ToList()) timer.FireIfDue();
        }

        private sealed class FakeTimer(FakeTime time, TimerCallback callback, object? state) : ITimer
        {
            private DateTimeOffset? _due;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _due = dueTime == Timeout.InfiniteTimeSpan ? null : time._now + dueTime;
                return true;
            }

            public void FireIfDue()
            {
                if (_due is not { } due || due > time._now) return;
                _due = null;
                callback(state);
            }

            public void Dispose() => _due = null;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    private readonly FakeTime _time = new();

    [Fact]
    public void TheStrongestLayerIsOnTop_AndTheOneBelowComesBack()
    {
        using var overlay = new DeckOverlayService(_time);
        int changes = 0;
        overlay.Changed += () => changes++;

        overlay.SetStatus("Build", "green", null);
        overlay.Notify("Mail", "new message", "#00ff00", TimeSpan.FromSeconds(5));
        Assert.Equal(OverlayKind.Notification, overlay.Current!.Kind);
        Assert.Equal("#00ff00", overlay.EdgeColorHex);

        overlay.ShowValue("Volume", 40);
        Assert.Equal(OverlayKind.Value, overlay.Current!.Kind);
        Assert.Equal("#00ff00", overlay.EdgeColorHex);   // the ring of a value does not end the notification's light

        _time.Advance(1.6);
        Assert.Equal(OverlayKind.Notification, overlay.Current!.Kind);

        _time.Advance(4);
        Assert.Equal(OverlayKind.Status, overlay.Current!.Kind);
        Assert.Null(overlay.EdgeColorHex);

        overlay.ClearStatus();
        Assert.Null(overlay.Current);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void TurningOn_KeepsTheValueRing_AndTheSameValueIsNotDrawnTwice()
    {
        using var overlay = new DeckOverlayService(_time);
        int changes = 0;
        overlay.Changed += () => changes++;

        overlay.ShowValue("Volume", 40);
        _time.Advance(1);
        overlay.ShowValue("Volume", 40);
        _time.Advance(1);

        Assert.NotNull(overlay.Current);
        Assert.Equal(1, changes);
        _time.Advance(1);
        Assert.Null(overlay.Current);
    }

    [Fact]
    public void AQuestion_IsAnsweredByItsKey_NotTooSoon_AndNotByAnother()
    {
        using var overlay = new DeckOverlayService(_time);
        string id = overlay.Ask("Deploy?", new[] { "Yes", "No" }, null, TimeSpan.FromSeconds(30))!;

        Assert.False(overlay.AnswerWithKey(11));   // the key was already on its way down
        _time.Advance(1);
        Assert.False(overlay.AnswerWithKey(0));    // not an answer
        Assert.Equal(QuestionState.Pending, overlay.GetQuestion(id)!.State);
        Assert.Null(overlay.Ask("Another?", new[] { "OK" }, null, TimeSpan.FromSeconds(30)));

        Assert.True(overlay.AnswerWithKey(13));
        var done = overlay.GetQuestion(id)!;
        Assert.Equal((QuestionState.Answered, "No", 1), (done.State, done.Answer, done.Index));
        Assert.Null(overlay.Current);
    }

    [Fact]
    public void AQuestion_CanBeDismissed_OrRunOut()
    {
        using var overlay = new DeckOverlayService(_time);
        string first = overlay.Ask("A?", new[] { "OK" }, null, TimeSpan.FromSeconds(10))!;
        Assert.True(overlay.Dismiss());
        Assert.False(overlay.Dismiss());
        Assert.Equal(QuestionState.Dismissed, overlay.GetQuestion(first)!.State);

        string second = overlay.Ask("B?", new[] { "OK" }, null, TimeSpan.FromSeconds(10))!;
        _time.Advance(11);
        Assert.Null(overlay.Current);
        Assert.Equal(QuestionState.TimedOut, overlay.GetQuestion(second)!.State);
        Assert.Null(overlay.GetQuestion("nope"));
    }

    [Theory]
    [InlineData(1, new[] { 12 })]
    [InlineData(2, new[] { 11, 13 })]
    [InlineData(5, new[] { 10, 11, 12, 13, 14 })]
    [InlineData(6, new int[0])]
    public void Answers_SitOnTheBottomRow(int count, int[] keys) => Assert.Equal(keys, QuestionLayout.KeysFor(count));

    [Fact]
    public void TheNoticeLight_BreathesInTheColour_EvenWithTheStatusLightsOff()
    {
        using var lights = new DeckStatusLightService(null, null, null, () => new StatusLightSettings { Enabled = false });
        lights.Start();

        lights.Notice = StatusLightResolver.Notice("#102030");
        Assert.Equal(((byte)16, (byte)32, (byte)48, LedEffect.Breathing), (lights.Current!.Value.R, lights.Current.Value.G, lights.Current.Value.B, lights.Current.Value.Effect));

        lights.Notice = StatusLightResolver.Notice(null);
        Assert.Null(lights.Current);
    }

    [Theory]
    [InlineData("Deploy to production now?", null)]
    [InlineData("A very long message that cannot possibly fit on a round screen of two hundred and forty pixels, however small it is drawn", null)]
    [InlineData("63%", 63)]
    public void TheDialPicture_KeepsItsTextInsideTheSafeCircle(string text, int? percent)
    {
        using var bitmap = SKBitmap.Decode(ButtonImageRenderer.RenderDialOverlay("Title", text, "#FF0000", percent));
        Assert.Equal((240, 240), (bitmap.Width, bitmap.Height));

        // between the safe circle (radius 85) and the ring (from radius 105) nothing is drawn
        for (int angle = 0; angle < 360; angle += 2)
        {
            double a = angle * Math.PI / 180;
            var pixel = bitmap.GetPixel(120 + (int)(98 * Math.Cos(a)), 120 + (int)(98 * Math.Sin(a)));
            Assert.True(pixel.Red < 40 && pixel.Green < 40 && pixel.Blue < 40, $"something is drawn at {angle}°");
        }
    }

    [Fact]
    public void AnAnswerKey_IsFilledWithTheQuestionColour()
    {
        using var bitmap = SKBitmap.Decode(ButtonImageRenderer.RenderAnswerKey("Yes", "#0000FF"));
        var pixel = bitmap.GetPixel(12, 12);
        Assert.True(pixel.Blue > 200 && pixel.Red < 60);
    }

    [Fact]
    public void JapaneseText_IsNotHandedToTheEmojiFont()
    {
        var typeface = ButtonImageRenderer.ResolveTypeface("日本語", null);
        using var font = new SKFont(typeface);
        Assert.NotEqual(0, font.GetGlyph('日'));
    }

    // ── routes ──────────────────────────────────────────────────────────────────────────────

    /// <summary>A running app with an overlay, and the client that the CLI and the MCP server use.</summary>
    private sealed class App : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_dialcli_" + Guid.NewGuid().ToString("N"));
        private readonly LocalApiServer _server;

        public App(IDeckOverlayService overlay)
        {
            _server = new LocalApiServer(new ProfileService(_dir, new PlainProtection()), new PlainProtection(),
                options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = _dir })
            { Overlay = overlay };
            _server.Start();
        }

        public ILocalApiClient Connect() => new LocalApiClient(new ApiConnection(_server.Port, _server.Token));

        public void Dispose()
        {
            _server.Dispose();
            try { Directory.Delete(_dir, true); } catch { }
        }
    }

    private async Task AnswerWhenAsked(DeckOverlayService overlay, int key)
    {
        for (int i = 0; i < 500 && overlay.Current?.Kind != OverlayKind.Question; i++) await Task.Delay(10);
        _time.Advance(1);
        Assert.True(overlay.AnswerWithKey(key));
    }

    [Fact]
    public async Task TheCommandLine_ShowsMessages_AndPrintsTheAnswer()
    {
        using var overlay = new DeckOverlayService(_time);
        using var app = new App(overlay);
        var cli = new CliRunner(app.Connect);
        var output = new StringWriter();
        var error = new StringWriter();

        Assert.Equal(0, await cli.RunAsync(new[] { "status-set", "running", "--title", "CI" }, output, error));
        Assert.Equal("CI", overlay.Current!.Title);
        Assert.Equal(0, await cli.RunAsync(new[] { "status-set", "--clear" }, output, error));
        Assert.Null(overlay.Current);
        Assert.Equal(0, await cli.RunAsync(new[] { "notify", "done", "--seconds", "3" }, output, error));
        Assert.Equal(1, await cli.RunAsync(new[] { "notify", "done", "--seconds", "soon" }, output, error));
        Assert.Equal(1, await cli.RunAsync(new[] { "ask", "Go?" }, output, error));

        output.GetStringBuilder().Clear();
        var asking = cli.RunAsync(new[] { "ask", "Go?", "Yes", "No" }, output, error);
        await AnswerWhenAsked(overlay, 13);
        Assert.Equal(0, await asking);
        Assert.Equal("No", output.ToString().Trim());
    }

    [Fact]
    public async Task TheDeckMcpServer_OffersOnlyDeckTools_AndWaitsForTheAnswer()
    {
        using var overlay = new DeckOverlayService(_time);
        using var app = new App(overlay);
        var server = new McpServer(app.Connect, deckOnly: true);

        async Task<JsonElement> Ask(string method, string parameters)
        {
            var input = new StringReader($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{parameters}}}""");
            var output = new StringWriter();
            await server.RunAsync(input, output);
            using var doc = JsonDocument.Parse(output.ToString());
            return doc.RootElement.Clone();
        }

        var tools = (await Ask("tools/list", "{}")).GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString()).ToList();
        Assert.Equal(new[] { "list_modules", "read_controls", "notify", "show_status", "ask_physical" }, tools);
        Assert.True((await Ask("tools/call", """{"name":"set_control","arguments":{}}""")).TryGetProperty("error", out _));

        // No module is connected here: that must not read as five faders at zero.
        var controls = (await Ask("tools/call", """{"name":"read_controls","arguments":{}}""")).GetProperty("result");
        Assert.False(controls.GetProperty("isError").GetBoolean());
        using (var read = JsonDocument.Parse(controls.GetProperty("content")[0].GetProperty("text").GetString()!))
        {
            Assert.False(read.RootElement.GetProperty("standby").GetBoolean());
            Assert.False(read.RootElement.TryGetProperty("faders", out var faders) && faders.ValueKind != JsonValueKind.Null);
        }

        var asking = Ask("tools/call", """{"name":"ask_physical","arguments":{"question":"Go?","answers":["Yes","No"]}}""");
        await AnswerWhenAsked(overlay, 11);
        var answer = (await asking).GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        Assert.Equal("Answer: Yes", answer);
    }

    private sealed class PlainProtection : ISecretProtectionService
    {
        public bool IsProtected(string? value) => false;
        public string? Protect(string? plainText) => plainText;
        public string? Unprotect(string? cipherText) => cipherText;
    }

    [Fact]
    public async Task TheRoutes_ShowMessages_AskAndReportTheAnswer()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_dial_" + Guid.NewGuid().ToString("N"));
        using var overlay = new DeckOverlayService(_time);
        using var server = new LocalApiServer(new ProfileService(dir, new PlainProtection()), new PlainProtection(),
            options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = dir })
        { Overlay = overlay };
        server.Start();
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}/") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);

        async Task<(HttpStatusCode Status, JsonElement Body)> Post(string path, string json)
        {
            using var response = await http.PostAsync(path, new StringContent(json, Encoding.UTF8, "application/json"));
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return (response.StatusCode, doc.RootElement.Clone());
        }

        try
        {
            Assert.Equal(HttpStatusCode.OK, (await Post("api/status", """{"title":"CI","text":"running"}""")).Status);
            Assert.Equal(OverlayKind.Status, overlay.Current!.Kind);
            Assert.Equal(HttpStatusCode.OK, (await Post("api/notify", """{"text":"done","seconds":3}""")).Status);
            Assert.Equal(OverlayKind.Notification, overlay.Current!.Kind);

            var bad = await Post("api/notify", """{"text":"","color":"red","seconds":600}""");
            Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.Status);
            Assert.Equal(3, bad.Body.GetProperty("errors").GetArrayLength());
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post("api/ask", """{"question":"Go?","answers":[]}""")).Status);
            Assert.Equal(HttpStatusCode.BadRequest, (await Post("api/ask", "{")).Status);

            var asked = await Post("api/ask", """{"question":"Go?","answers":["Yes","No"],"timeoutSeconds":30}""");
            Assert.Equal(HttpStatusCode.OK, asked.Status);
            string id = asked.Body.GetProperty("id").GetString()!;
            Assert.Equal(HttpStatusCode.Conflict, (await Post("api/ask", """{"question":"And?","answers":["OK"]}""")).Status);

            _time.Advance(1);
            overlay.AnswerWithKey(11);
            using var result = JsonDocument.Parse(await http.GetStringAsync("api/ask/" + id));
            Assert.Equal("answered", result.RootElement.GetProperty("state").GetString());
            Assert.Equal("Yes", result.RootElement.GetProperty("answer").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("api/ask/unknown")).StatusCode);

            _time.Advance(10);
            Assert.Equal(HttpStatusCode.OK, (await Post("api/status", """{"clear":true}""")).Status);
            Assert.Null(overlay.Current);
        }
        finally
        {
            server.Stop();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
