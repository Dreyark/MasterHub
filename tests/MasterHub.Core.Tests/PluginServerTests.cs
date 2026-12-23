using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MasterHub.Core.Integrations.StreamDeck;

namespace MasterHub.Core.Tests;

/// <summary>What the plugin server gives, and to whom: the pages of a key carry its saved settings.</summary>
public sealed class PluginServerTests : IDisposable
{
    private const string Plugin = "com.test.weather";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mh_srv_" + Guid.NewGuid().ToString("N"));
    private readonly StreamDeckWebSocketServer _server = new(29140);
    private readonly HttpClient _http = new();

    public PluginServerTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "ui"));
        File.WriteAllText(Path.Combine(_folder, "ui", "pi.html"), "<html><body>PI</body></html>");
        _server.PluginFolderResolver = uuid => uuid == Plugin ? _folder : null;
        _server.Start();
        _server.AssociateContext("key_4_abc", Plugin, "com.test.weather.show", "{\"token\":\"s3cret\"}");
    }

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        try { Directory.Delete(_folder, true); } catch { }
    }

    [Fact]
    public async Task TheAppsOwnAddress_GivesThePage_WithTheSettingsOfItsKey()
    {
        var answer = await _http.GetAsync(_server.PluginUrl(Plugin, "ui/pi.html") + "?context=key_4_abc&action=com.test.weather.show");

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains("s3cret", await answer.Content.ReadAsStringAsync());
        Assert.False(answer.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Theory]
    [InlineData("/plugin/com.test.weather/ui/pi.html?context=key_4_abc")]
    [InlineData("/plugin/00000000000000000000000000000000/com.test.weather/ui/pi.html?context=key_4_abc")]
    [InlineData("/__shutdown")]
    public async Task WithoutTheSecretOfThisRun_ThereIsNothing(string path)
    {
        var answer = await _http.GetAsync($"http://127.0.0.1:{_server.Port}{path}");

        Assert.Equal(HttpStatusCode.NotFound, answer.StatusCode);
        Assert.True(_server.IsRunning);
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("null")]
    public async Task AForeignPage_IsRefused_EvenWithTheRightAddress(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _server.PluginUrl(Plugin, "ui/pi.html") + "?context=key_4_abc");
        request.Headers.TryAddWithoutValidation("Origin", origin);

        var answer = await _http.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
    }

    [Theory]
    [InlineData("key_9_other")]
    [InlineData("\";alert(1);//")]
    public async Task AContextTheAppNeverGave_GetsNoSettingsAndNoScript(string context)
    {
        string html = await _http.GetStringAsync(_server.PluginUrl(Plugin, "ui/pi.html") + "?context=" + Uri.EscapeDataString(context));

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("alert(1)", html);
    }

    [Fact]
    public void ANewKeyWithoutSettings_DoesNotInheritThoseOfTheContextBefore()
    {
        _server.AssociateContext("key_4_abc", Plugin, "com.test.weather.show");

        Assert.DoesNotContain("s3cret", _server.GetKeySettings("key_4_abc") ?? "");
    }

    [Theory]
    [InlineData("https://example.com/a?b=1", true)]
    [InlineData("http://192.168.1.10/", true)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("C:\\Windows\\System32\\calc.exe", false)]
    [InlineData("\\\\server\\share\\run.exe", false)]
    [InlineData("ms-settings:privacy", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void APlugin_MayOpenOnlyWebAddresses(string url, bool allowed) =>
        Assert.Equal(allowed, StreamDeckPluginHost.IsWebAddress(url, out _));
}

/// <summary>Key instances of plugins: the same place on another page is another key (its own settings, title and picture).</summary>
public sealed class PluginContextTests : IDisposable
{
    private const string Plugin = "com.test.clock";
    private const string Show = "com.test.clock.show";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mh_ctx_" + Guid.NewGuid().ToString("N"));
    private readonly StreamDeckPluginHost _host;
    private readonly ClientWebSocket _plugin = new();
    private readonly List<(int Key, string Json)> _settings = new();
    private readonly List<(int Key, string? Title)> _titles = new();
    private readonly List<(string Name, string? Context)> _received = new();

    public PluginContextTests()
    {
        string plugins = Path.Combine(_root, "plugins"), elgato = Path.Combine(_root, "elgato");
        Directory.CreateDirectory(plugins);
        Directory.CreateDirectory(elgato);
        _host = new StreamDeckPluginHost(29160, plugins, elgato);
        _host.KeySettingsUpdated += (key, json) => { lock (_settings) _settings.Add((key, json)); };
        _host.KeyTitleUpdated += (key, title) => { lock (_titles) _titles.Add((key, title)); };
    }

    public void Dispose()
    {
        _plugin.Dispose();
        _host.Dispose();
        try { Directory.Delete(_root, true); } catch { }
    }

    private async Task ConnectAsync()
    {
        await _host.StartAsync();
        await _plugin.ConnectAsync(new Uri($"ws://127.0.0.1:{_host.Port}"), CancellationToken.None);
        await SendAsync(new { @event = "registerPlugin", uuid = Plugin });
        await SendAsync(new { @event = "getSettings", context = "registered" });   // answered after the registration is done
        while (Context(await NextAsync("didReceiveSettings")) != "registered") { }
    }

    [Fact]
    public async Task APluginThatStartsLate_IsToldOnce_AboutTheKeyThatIsOnTheDeckNow()
    {
        _host.KeyScope = "p|page:1";
        await _host.SendWillAppearAsync(4, Plugin, Show, null);
        await _host.SendWillDisappearAsync(4, Plugin, Show);
        _host.KeyScope = "p|page:2";
        await _host.SendWillAppearAsync(4, Plugin, Show, "{\"city\":\"Oslo\"}");
        await _host.SendKeyDownAsync(4, Plugin, Show);     // pressed while the plugin was starting: still gets there

        await ConnectAsync();
        await SendAsync(new { @event = "getSettings", context = "end" });
        while (!_received.Any(r => r.Context == "end") || !_received.Any(r => r.Name == "keyDown")) await NextAsync(null);

        string now = StreamDeckPluginHost.ContextFor("p|page:2", 4, Plugin, Show);
        Assert.Equal(new (string, string?)[] { ("willAppear", now), ("keyDown", now) }, _received.Where(r => r.Name is "willAppear" or "willDisappear" or "keyDown"));
    }

    private Task SendAsync(object message) =>
        _plugin.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>Reads what the plugin gets until an event with this name comes.</summary>
    private async Task<JsonElement> NextAsync(string? name)
    {
        using var limit = new CancellationTokenSource(5000);
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var text = new StringBuilder();
            WebSocketReceiveResult part;
            do
            {
                part = await _plugin.ReceiveAsync(buffer, limit.Token);
                text.Append(Encoding.UTF8.GetString(buffer, 0, part.Count));
            } while (!part.EndOfMessage);

            var message = JsonDocument.Parse(text.ToString()).RootElement;
            string got = message.GetProperty("event").GetString()!;
            _received.Add((got, message.TryGetProperty("context", out var c) ? c.GetString() : null));
            if (name == null || got == name) return message;
        }
    }

    private static string Context(JsonElement message) => message.GetProperty("context").GetString()!;

    private async Task<string> ShowAsync(string scope, string? settings)
    {
        _host.KeyScope = scope;
        await _host.SendWillAppearAsync(4, Plugin, Show, settings);
        return Context(await NextAsync("willAppear"));
    }

    [Fact]
    public async Task LateSettingsOfAKeyOnAnotherPage_AreNotWrittenToTheKeyThatTookItsPlace_AndWaitForIt()
    {
        await ConnectAsync();
        string first = await ShowAsync("p|page:1", "{\"server\":\"one\"}");
        await _host.SendWillDisappearAsync(4, Plugin, Show);
        string second = await ShowAsync("p|page:2", null);
        Assert.NotEqual(first, second);

        await SendAsync(new { @event = "setSettings", context = first, payload = new { server = "one", saved = true } });
        await SendAsync(new { @event = "getSettings", context = second });
        var answer = await NextAsync("didReceiveSettings");
        while (Context(answer) != second) answer = await NextAsync("didReceiveSettings");

        Assert.DoesNotContain("one", answer.GetRawText());
        lock (_settings) Assert.Empty(_settings);

        await _host.SendWillDisappearAsync(4, Plugin, Show);
        Assert.Equal(first, await ShowAsync("p|page:1", "{\"server\":\"one\"}"));
        lock (_settings) Assert.Contains(_settings, s => s.Key == 4 && s.Json.Contains("saved"));
    }

    [Fact]
    public async Task ATitle_ReachesOnlyTheKeyThatIsOnTheDeck_AndNoTitleTakesItBack()
    {
        await ConnectAsync();
        string first = await ShowAsync("p|page:1", null);
        await _host.SendWillDisappearAsync(4, Plugin, Show);
        string second = await ShowAsync("p|page:2", null);

        await SendAsync(new { @event = "setTitle", context = first, payload = new { title = "late" } });
        await SendAsync(new { @event = "setTitle", context = second, payload = new { title = "21°" } });
        await SendAsync(new { @event = "setTitle", context = second, payload = new { } });

        Assert.True(SpinWait.SpinUntil(() => { lock (_titles) return _titles.Count >= 2; }, 5000));
        lock (_titles) Assert.Equal(new (int, string?)[] { (4, "21°"), (4, null) }, _titles);
    }

    [Fact]
    public async Task TheRelease_GoesToTheContextThatWasPressed_EvenAfterAPageChange()
    {
        await ConnectAsync();
        string first = await ShowAsync("p|page:1", null);
        await _host.SendKeyDownAsync(4, Plugin, Show);
        Assert.Equal(first, Context(await NextAsync("keyDown")));

        await _host.SendWillDisappearAsync(4, Plugin, Show);
        await ShowAsync("p|page:2", null);
        await _host.SendKeyUpAsync(4, Plugin, Show);

        Assert.Equal(first, Context(await NextAsync("keyUp")));
    }
}
