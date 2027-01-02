using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MasterHub.Cli;
using MasterHub.Cli.Mcp;
using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.Core.Tests;

public class AssistantGuardTests
{
    [Theory]
    [InlineData(@"C:\tools\run.bat", true)]
    [InlineData(@"C:\tools\run.PS1", true)]
    [InlineData("cmd", true)]
    [InlineData("cmd.exe /c del *", true)]
    [InlineData("powershell -enc AAAA", true)]
    [InlineData(@"C:\Windows\System32\wscript.exe", true)]
    [InlineData(@"C:\setup\installer.msi", true)]
    [InlineData(@"C:\Program Files\App\app.exe", false)]
    [InlineData(@"C:\Users\me\Documents\notes.txt", false)]
    [InlineData("notepad", false)]
    [InlineData("", false)]
    // the same file by another spelling
    [InlineData(@"C:\tools\run.bat.", true)]
    [InlineData(@"C:\tools\run.bat . .", true)]
    [InlineData(@"""C:\my tools\run.bat"" ", true)]
    [InlineData("cmd.exe\t/c del *", true)]
    [InlineData("%ComSpec%", true)]
    [InlineData("file:///C:/tools/run%2Ebat", true)]
    [InlineData("file:///C:/tools/run.bat?x", true)]
    [InlineData(@"shell:AppsFolder\{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\cmd.exe", true)]
    [InlineData(@"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", true)]
    // more kinds of scripts, installers and shells
    [InlineData(@"C:\x\setup.msix", true)]
    [InlineData(@"C:\x\setup.appinstaller", true)]
    [InlineData("ms-appinstaller:?source=https://host.test/a", true)]
    [InlineData(@"C:\x\tool.py", true)]
    [InlineData(@"C:\x\link.url", true)]
    [InlineData("wt", true)]
    // what people really put on a key
    [InlineData("steam://rungameid/570", false)]
    [InlineData("ms-settings:display", false)]
    [InlineData("https://example.com", false)]
    [InlineData("https://example.pl/", false)]
    [InlineData(@"shell:AppsFolder\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", false)]
    [InlineData(@"%ProgramFiles%\App\app.exe", false)]
    [InlineData(@"C:\Users\me\My Files\report 2.docx", false)]
    [InlineData("file:///C:/Users/me/notes%20a.txt", false)]
    [InlineData(@"C:\Users\me\Documents\", false)]
    [InlineData(@"C:\Users\me\Python.pdf", false)]
    [InlineData(@"C:\Users\me\Python course\intro.pdf", false)]
    [InlineData(@"C:\Python312\python.exe", true)]
    [InlineData(@"C:\Python312\PYTHON.EXE -c x", true)]
    public void RiskyTargets_AreRecognised(string target, bool risky) => Assert.Equal(risky, AssistantGuard.IsRiskyTarget(target));

    [Fact]
    public void AScriptNamedWithoutItsEnding_IsRecognised_AFolderIsNot()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_risky_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "python"));
            File.WriteAllText(Path.Combine(dir, "run.bat"), "");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "");

            Assert.True(AssistantGuard.IsRiskyTarget(Path.Combine(dir, "run")));   // Windows runs run.bat
            Assert.True(AssistantGuard.IsRiskyTarget("file:///" + dir.Replace('\\', '/') + "/run"));
            Assert.False(AssistantGuard.IsRiskyTarget(Path.Combine(dir, "notes")));
            Assert.False(AssistantGuard.IsRiskyTarget(Path.Combine(dir, "python")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("Alt+F4", true)]
    [InlineData("alt + f4", true)]
    [InlineData("Ctrl+W", true)]
    [InlineData("Control+Shift+Delete", true)]
    [InlineData("Shift+Ctrl+Delete", true)]
    [InlineData("Delete", true)]
    [InlineData("Del", true)]
    [InlineData("Alt F4", true)]
    [InlineData("Alt+F4+Alt", true)]
    [InlineData("Shift + Del", true)]
    [InlineData("Ctrl+M|Alt+F4", true)]
    [InlineData("Ctrl+W|Ctrl+M", true)]
    [InlineData("Alt+F4 |x |y", true)]       // three parts: the deck sends the whole text as one shortcut
    [InlineData("Ctrl+M|Ctrl+Shift+M", false)]
    [InlineData("Ctrl+Shift+M", false)]
    [InlineData("Win+D", false)]
    [InlineData("Ctrl+S", false)]
    [InlineData("", false)]
    public void ClosingShortcuts_AreRecognised(string hotkey, bool destructive) => Assert.Equal(destructive, AssistantGuard.IsDestructiveHotkey(hotkey));

    [Fact]
    public void ASwitchBetweenTwoShortcuts_IsHeldToTheSameRule()
    {
        Assert.False(Check("keys.3", "HotkeySwitch", "Ctrl+M|Alt+F4").IsValid);
        Assert.True(Check("keys.3", "HotkeySwitch", "Ctrl+M|Ctrl+Shift+M").IsValid);
        Assert.False(Check("keys.3", "Hotkey", "Ctrl+Del+Shift").IsValid);
        Assert.True(Check("keys.3:hold", "Hotkey", "Alt F4").IsValid);
    }

    private static ValidationResult Check(string control, string action, string? parameter = null, bool power = false) =>
        ProfileValidator.Validate(new[] { new ControlChange { Control = control, Action = action, Parameter = parameter } }, 1, new AssistantLimits(power));

    [Theory]
    [InlineData("SystemShutdown")]
    [InlineData("SystemRestart")]
    [InlineData("SystemSleep")]
    [InlineData("JetKvmPowerLong")]
    [InlineData("JetKvmReset")]
    [InlineData("CloseApplication")]
    public void ClosingActions_AreRefusedOnAPress_AndSayWhatToUse(string action)
    {
        var result = Check("keys.3", action);

        Assert.False(result.IsValid);
        Assert.Contains("keys.3:hold", string.Join(' ', result.Errors));   // the reason and the way out, for the model
    }

    [Theory]
    [InlineData("SystemShutdown")]
    [InlineData("JetKvmReset")]
    [InlineData("CloseApplication")]
    public void ClosingActions_AreAcceptedOnAHold_EvenWithMorePower(string action)
    {
        Assert.True(Check("keys.3:hold", action).IsValid);
        Assert.False(Check("keys.3:double", action).IsValid);
        Assert.False(Check("keys.3", action, power: true).IsValid);   // "more power" never lifts the hold rule
    }

    [Fact]
    public void AClosingHotkey_NeedsAHold_AnOrdinaryOneDoesNot()
    {
        Assert.False(Check("keys.0", "Hotkey", "Alt+F4").IsValid);
        Assert.True(Check("keys.0:hold", "Hotkey", "Alt+F4").IsValid);
        Assert.True(Check("keys.0", "Hotkey", "Ctrl+Shift+M").IsValid);
    }

    [Fact]
    public void ArbitraryServiceCalls_AreRefused_UnlessMorePowerIsOn()
    {
        var refused = Check("keys.0", "HomeAssistantCallService", "light.turn_on");
        Assert.False(refused.IsValid);
        Assert.Contains("HomeAssistantTurnOn", string.Join(' ', refused.Errors));

        Assert.True(Check("keys.0", "HomeAssistantCallService", "light.turn_on", power: true).IsValid);
        Assert.True(Check("keys.0", "HomeAssistantToggle", "light.desk").IsValid);
    }

    [Fact]
    public void ScriptsAndShells_AreNotOpened_UnlessMorePowerIsOn()
    {
        Assert.False(Check("keys.0", "OpenApplication", @"C:\x\clean.bat").IsValid);
        Assert.False(Check("keys.0", "OpenFile", "powershell").IsValid);
        Assert.True(Check("keys.0", "OpenApplication", @"C:\x\clean.bat", power: true).IsValid);
        Assert.True(Check("keys.0", "OpenApplication", @"C:\Program Files\App\app.exe").IsValid);
    }

    [Fact]
    public void OneRequest_MayChangeTheSameKeyOnTwoPages_ButNotTwiceOnOne()
    {
        static string Errors(params ControlChange?[] changes) => string.Join("\n", ProfileValidator.Validate(changes!, pageCount: 2).Errors);
        static ControlChange Key(string control, int? page) => new() { Control = control, Page = page, Title = "Hi" };

        Assert.Equal("", Errors(Key("keys.3", 1), Key("keys.3", 2)));
        Assert.Contains("more than once", Errors(Key("keys.3", null), Key("keys.3", 1)));   // no page is page 1
        Assert.Contains("more than once", Errors(Key("keys.3", 2), Key("keys.03", 2)));
        Assert.Contains("controls[1]", Errors(Key("keys.3", 1), null));
    }

    [Fact]
    public void WithoutLimits_NothingIsRefused_ItsTheUsersOwnScript()
    {
        var result = ProfileValidator.Validate(new[] { new ControlChange { Control = "keys.3", Action = "SystemShutdown" } }, 1);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ALookOnlyChange_IsNeverBlocked()
    {
        var result = ProfileValidator.Validate(new[] { new ControlChange { Control = "keys.3", Title = "Hi" } }, 1, new AssistantLimits());

        Assert.True(result.IsValid);
    }
}

/// <summary>T-26: the MCP server, over the real local API.</summary>
public sealed class McpTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_mcp_" + Guid.NewGuid().ToString("N"));
    private readonly FakeProtection _protection = new();
    private readonly ProfileService _profiles;
    private readonly LocalApiServer _server;
    private readonly FakeHost _host = new();
    private int _connects;

    private sealed class FakeProtection : ISecretProtectionService
    {
        public bool IsProtected(string? value) => value?.StartsWith("enc:v1:") == true;
        public string? Protect(string? plainText) => string.IsNullOrEmpty(plainText) || IsProtected(plainText) ? plainText : "enc:v1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        public string? Unprotect(string? cipherText) => IsProtected(cipherText) ? Encoding.UTF8.GetString(Convert.FromBase64String(cipherText!["enc:v1:".Length..])) : cipherText;
    }

    private sealed class FakeHost : ILocalApiHost
    {
        public List<string> Activated { get; } = new();
        public List<(LightsMode Mode, string? Color)> Lights { get; } = new();
        public bool ActivateProfile(string profileId) { Activated.Add(profileId); return true; }
        public void FlushActiveProfile() { }
        public void ProfileChanged(string profileId) { }
        public bool SetLights(LightsMode mode, string? colorHex) { Lights.Add((mode, colorHex)); return true; }
    }

    public McpTests()
    {
        _profiles = new ProfileService(_dir, _protection);
        _server = new LocalApiServer(_profiles, _protection, options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = _dir }) { Host = _host };
        _server.Start();
    }

    public void Dispose()
    {
        _server.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private McpServer Server(bool power = false) => new(() =>
    {
        _connects++;
        return new LocalApiClient(ApiConnection.Read(_dir, _protection), assistant: power ? "assistant-power" : "assistant");
    });

    private static async Task<JsonObject> Ask(McpServer server, string method, object? args = null, int id = 1)
    {
        string request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = args == null ? null : JsonNode.Parse(JsonSerializer.Serialize(args)) }.ToJsonString();
        return (JsonObject)JsonNode.Parse((await server.HandleAsync(request))!)!;
    }

    private static async Task<(bool IsError, string Text)> Call(McpServer server, string tool, object? arguments = null)
    {
        var answer = await Ask(server, "tools/call", new { name = tool, arguments = arguments ?? new { } });
        var result = answer["result"]!.AsObject();
        return (result["isError"]!.GetValue<bool>(), result["content"]![0]!["text"]!.GetValue<string>());
    }

    private string ActiveId => _profiles.GetActiveProfile().Id;

    // ── protocol ────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("2025-11-25")]
    [InlineData("2025-06-18")]
    [InlineData("2025-03-26")]
    [InlineData("2024-11-05")]
    public async Task Initialize_EchoesAVersionItSpeaks(string version)
    {
        var answer = await Ask(Server(), "initialize", new { protocolVersion = version, capabilities = new { }, clientInfo = new { name = "t", version = "1" } });

        Assert.Equal(version, answer["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("masterhub", answer["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.NotNull(answer["result"]!["capabilities"]!["tools"]);
    }

    [Fact]
    public async Task Initialize_WithAnUnknownVersion_AnswersWithItsNewest()
    {
        var answer = await Ask(Server(), "initialize", new { protocolVersion = "1999-01-01" });

        Assert.Equal(McpServer.SupportedVersions[0], answer["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task ANotification_GetsNoAnswer()
    {
        Assert.Null(await Server().HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
    }

    [Fact]
    public async Task Ping_AndUnknownMethods_AndBrokenInput_AreAnsweredProperly()
    {
        var server = Server();

        Assert.NotNull((await Ask(server, "ping"))["result"]);
        Assert.Equal(-32601, (await Ask(server, "nope"))["error"]!["code"]!.GetValue<int>());

        var broken = JsonNode.Parse((await server.HandleAsync("{not json"))!)!;
        Assert.Equal(-32700, broken["error"]!["code"]!.GetValue<int>());
        Assert.Null(broken["id"]);
    }

    [Fact]
    public async Task TheAnswerCarriesTheRequestsId()
    {
        var answer = await Ask(Server(), "ping", id: 42);

        Assert.Equal(42, answer["id"]!.GetValue<int>());
        Assert.Equal("2.0", answer["jsonrpc"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolsList_HasTheDesignTools_AndNoRawHidTool()
    {
        var answer = await Ask(Server(), "tools/list");
        var names = answer["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();

        Assert.Equal(new[] { "design_guide", "list_modules", "list_actions", "list_profiles", "get_profile", "activate_profile", "preview_key", "set_control", "clear_control", "set_lights", "set_scene", "list_icons", "create_profile", "add_page", "delete_page", "add_image", "add_animation", "list_apps", "read_controls", "notify", "show_status", "ask_physical" }, names);
        Assert.DoesNotContain(names, n => n.Contains("hid", StringComparison.OrdinalIgnoreCase) || n.Contains("raw", StringComparison.OrdinalIgnoreCase));
        Assert.All(answer["result"]!["tools"]!.AsArray(), t => Assert.Equal("object", t!["inputSchema"]!["type"]!.GetValue<string>()));
    }

    [Fact]
    public async Task AnUnknownTool_IsAProtocolError()
    {
        var answer = await Ask(Server(), "tools/call", new { name = "format_disk" });

        Assert.Equal(-32602, answer["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task TheDesignGuide_IsAResourceAndATool_AndStatesTheHardwareFacts()
    {
        var server = Server();

        var resource = await Ask(server, "resources/read", new { uri = McpServer.DesignGuideUri });
        string text = resource["result"]!["contents"]![0]!["text"]!.GetValue<string>();
        var (isError, tool) = await Call(server, "design_guide");

        Assert.False(isError);
        Assert.Equal(text, tool);
        Assert.Contains("72×72", text);
        Assert.Contains("no lights", text);
        Assert.Contains(":hold", text);
        Assert.Equal(-32002, (await Ask(server, "resources/read", new { uri = "masterhub://other" }))["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task TheLoop_AnswersEachRequestOnItsOwnLine_AndSkipsNotifications()
    {
        var input = new StringReader(
            """{"jsonrpc":"2.0","id":1,"method":"ping"}""" + "\n" +
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""" + "\n\n" +
            """{"jsonrpc":"2.0","id":2,"method":"ping"}""" + "\n");
        var output = new StringWriter();

        await Server().RunAsync(input, output);

        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal(new[] { 1, 2 }, lines.Select(l => JsonNode.Parse(l)!["id"]!.GetValue<int>()));
    }

    // ── profiles, pages, installed programs ─────────────────────────────────────────────────

    [Fact]
    public async Task CreateProfile_AddsItWithoutPuttingItOnTheDeck()
    {
        string before = ActiveId;

        var (isError, text) = await Call(Server(), "create_profile", new { name = "Streaming" });

        Assert.False(isError, text);
        Assert.Contains(_profiles.GetAllProfiles(), p => p.Name == "Streaming");
        Assert.Equal(before, ActiveId);

        var (again, why) = await Call(Server(), "create_profile", new { name = "streaming" });
        Assert.True(again);
        Assert.Contains("exists already", why);
    }

    [Fact]
    public async Task Pages_CanBeAdded_AndOnlyAnEmptyOneRemoved()
    {
        var server = Server();

        Assert.False((await Call(server, "add_page", new { name = "Edit" })).IsError);
        Assert.False((await Call(server, "set_control", new { control = "keys.3", action = "MediaPlayPause", page = 2 })).IsError);

        var (refused, why) = await Call(server, "delete_page", new { page = 2 });
        Assert.True(refused);
        Assert.Contains("clear them first", why);
        Assert.Equal(2, _profiles.GetActiveProfile().Pages.Count);

        Assert.False((await Call(server, "clear_control", new { control = "keys.3", page = 2 })).IsError);
        var (isError, text) = await Call(server, "delete_page", new { page = 2 });
        Assert.False(isError, text);
        Assert.Single(_profiles.GetActiveProfile().Pages);

        Assert.True((await Call(server, "delete_page", new { page = 1 })).IsError);
    }

    private sealed class FakeApps : MasterHub.Core.Apps.IInstalledAppsService
    {
        public IReadOnlyList<MasterHub.Core.Apps.InstalledApp> Apps { get; } = new[]
        {
            new MasterHub.Core.Apps.InstalledApp("a", "Notepad", MasterHub.Core.Apps.InstalledAppKind.StartMenu, @"C:\n.exe"),
            new MasterHub.Core.Apps.InstalledApp("steam:1", "Half Game", MasterHub.Core.Apps.InstalledAppKind.Steam, "steam://rungameid/1"),
        };
        public bool IsScanning => false;
        public DateTime? LastScanUtc => null;
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public event Action? Changed { add { } remove { } }
    }

    [Fact]
    public async Task ListApps_FiltersByNameAndGames()
    {
        _server.Apps = new FakeApps();

        var (_, games) = await Call(Server(), "list_apps", new { games_only = true });
        Assert.Contains("steam://rungameid/1", games);
        Assert.DoesNotContain("Notepad", games);

        var (_, found) = await Call(Server(), "list_apps", new { search = "note" });
        Assert.Contains("Notepad", found);
        Assert.DoesNotContain("Half Game", found);
    }

    // ── tools over the real API ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Profiles_AreListedAndOneIsRead()
    {
        _profiles.CreateProfile("Streaming", setAsActive: false);
        var server = Server();

        var (_, list) = await Call(server, "list_profiles");
        var (_, one) = await Call(server, "get_profile", new { profile = "stream" });

        using var doc = JsonDocument.Parse(list);
        Assert.Equal(ActiveId, doc.RootElement.GetProperty("active").GetString());
        Assert.Equal(2, doc.RootElement.GetProperty("profiles").GetArrayLength());
        Assert.Contains("Streaming", one);
    }

    [Fact]
    public async Task APartOfAnAmbiguousName_IsRefusedWithTheCandidates()
    {
        _profiles.CreateProfile("Focus work", setAsActive: false);
        _profiles.CreateProfile("Focus music", setAsActive: false);

        var (isError, text) = await Call(Server(), "activate_profile", new { profile = "focus" });

        Assert.True(isError);
        Assert.Contains("Focus music", text);
        Assert.Empty(_host.Activated);
    }

    [Fact]
    public async Task ActivateProfile_PutsItOnTheDeck()
    {
        var other = _profiles.CreateProfile("Streaming", setAsActive: false);

        var (isError, _) = await Call(Server(), "activate_profile", new { profile = "Streaming" });

        Assert.False(isError);
        Assert.Equal(new[] { other.Id }, _host.Activated);
    }

    [Fact]
    public async Task SetControl_ChangesAKey_AndOmittedProfileMeansTheActiveOne()
    {
        var (isError, text) = await Call(Server(), "set_control", new { control = "keys.2", action = "MediaNext", title = "Next", background = "#112233" });

        Assert.False(isError, text);
        var key = _profiles.GetActiveProfile().Keys.Single(k => k.Index == 2);
        Assert.Equal(DeckActionType.MediaNext, key.Action);
        Assert.Equal("Next", key.CustomTitle);
        Assert.Equal("#112233", key.BackgroundColorHex);
    }

    [Fact]
    public async Task RulesAndTimers_AreSet_AndAMisspeltFieldIsExplained()
    {
        var server = Server();
        var (isError, text) = await Call(server, "set_control", new { control = "keys.2", rules = new[] { new { when = "app_in_front", app = "obs64", background = "#B3261E", title = "LIVE" } } });
        Assert.False(isError, text);
        var rule = _profiles.GetActiveProfile().Keys.Single(k => k.Index == 2).LookRules!.Single();
        Assert.Equal((MasterHub.Core.Looks.LookConditionKind.AppInFront, "obs64", "#B3261E", "LIVE"), (rule.When.Kind, rule.When.Text, rule.BackgroundColorHex, rule.Title));

        (isError, text) = await Call(server, "set_control", new { control = "keys.3", action = "TimerPomodoro", timer = new { work_minutes = 50, auto_start = true } });
        Assert.False(isError, text);
        var timer = _profiles.GetActiveProfile().Keys.Single(k => k.Index == 3).Timer!;
        Assert.Equal((50, true), (timer.WorkMinutes, timer.AutoStartNextPhase));

        foreach (var (wrong, reason) in new (object, string)[]
        {
            (new { control = "keys.2", rules = new[] { new { when = "mic_muted", colour = "#B3261E" } } }, "text_color"),
            (new { control = "keys.2", rules = new[] { new { when = "cpu_above", above = "high", title = "x" } } }, "rules.above"),
            (new { control = "keys.2", rules = "mic_muted" }, "list"),
            (new { control = "keys.3", action = "TimerCountdown", timer = new { minutes = 5 } }, "seconds"),
            (new { control = "keys.3", action = "TimerCountdown", timer = new { ring = "yes" } }, "true or false")
        })
        {
            (isError, text) = await Call(server, "set_control", wrong);
            Assert.True(isError);
            Assert.Contains(reason, text);
        }
    }

    [Fact]
    public async Task TheFaceOfTheDial_IsSet_AndAMisspeltFieldIsExplained()
    {
        var server = Server();
        var (isError, text) = await Call(server, "set_control", new { control = "dial", face = "live_value", show_timers = true,
            live_value = new { source = "home_assistant", entity_id = "sensor.power", after = " W", maximum = 3000, warn_at = 2000.5 } });
        Assert.False(isError, text);
        var dial = _profiles.GetActiveProfile().Dial;
        Assert.Equal((DialWidgets.LiveValue, true, "sensor.power", 3000d, 2000.5), (dial.DisplayWidget, dial.ShowTimers, dial.LiveValue!.EntityId, dial.LiveValue.Maximum, dial.LiveValue.WarnAt));

        (isError, text) = await Call(server, "set_control", new { control = "dial", live_value = new { source = "weather", town = "Gdynia" } });
        Assert.True(isError);
        Assert.Contains("entity_id", text);
        (isError, text) = await Call(server, "set_control", new { control = "dial", live_value = new { source = "weather", city = "Gdynia", decimals = "two" } });
        Assert.True(isError);
        Assert.Contains("whole number", text);
        (isError, text) = await Call(server, "set_control", new { control = "dial", live_value = new { source = "web_address", url = "https://a.example" } });
        Assert.True(isError);
        Assert.Contains("more power", text);

        (isError, text) = await Call(server, "set_control", new { control = "keys.3", title = "Mouse", live_value = new { source = "mouse_battery", after = "%" } });
        Assert.False(isError, text);
        Assert.Equal(DeckActionType.LiveValue, _profiles.GetActiveProfile().Keys.Single(k => k.Index == 3).Action);
        (isError, text) = await Call(server, "set_control", new { control = "keys.5", title = "Disk", live_value = new { source = "obs", obs_stat = "free_space", alert_at = 5, worse = "lower" } });
        Assert.False(isError, text);
        (isError, text) = await Call(server, "set_control", new { control = "keys.6", title = "CPU", live_value = new { source = "computer", pc_stat = "cpu_load", refresh_seconds = 1, maximum = 100 } });
        Assert.False(isError, text);
        Assert.Equal(1, _profiles.GetActiveProfile().Keys.Single(k => k.Index == 6).LiveValue!.RefreshSeconds);
        (isError, text) = await Call(server, "set_control", new { control = "keys.4", title = "Live", live_value = new { source = "youtube_viewers", channel = "@ann" } });
        Assert.False(isError, text);
        Assert.Equal("@ann", _profiles.GetActiveProfile().Keys.Single(k => k.Index == 4).LiveValue!.Channel);
        var preview = await Ask(server, "tools/call", new { name = "preview_key", arguments = new { title = "Mouse", live_value = new { source = "mouse_battery" } } });
        Assert.False(preview["result"]!["isError"]?.GetValue<bool>() ?? false);
        (isError, text) = await Call(server, "set_control", new { control = "dial", more_faces = new object[] { new { face = "clock" }, new { live_value = new { source = "mouse_battery", caption = "Mouse" } } } });
        Assert.False(isError, text);
        Assert.Equal("Mouse", _profiles.GetActiveProfile().Dial.MoreFaces![1].LiveValue!.Caption);
        Assert.True((await Call(server, "set_control", new { control = "dial", more_faces = "clock" })).IsError);

        Assert.False((await Call(server, "set_control", new { control = "dial", face = "clock" })).IsError);
        Assert.Equal(DialWidgets.Clock, _profiles.GetActiveProfile().Dial.DisplayWidget);
    }

    [Fact]
    public async Task AStyle_IsSet_AndAMisspeltOneIsExplained()
    {
        var server = Server();
        var (isError, text) = await Call(server, "set_control", new { control = "keys.2", style = new { background = "gradient", pattern = "stripes", badge = 3, mirror = true } });

        Assert.False(isError, text);
        var style = _profiles.GetActiveProfile().Keys.Single(k => k.Index == 2).Style!;
        Assert.Equal((KeyBackgroundStyle.Gradient, KeyPatternKind.Stripes, "3", true), (style.Background, style.Pattern, style.BadgeText, style.MirrorPicture));

        (isError, text) = await Call(server, "set_control", new { control = "keys.2", style = new { colour = "#112233" } });
        Assert.True(isError);
        Assert.Contains("badge_color", text);

        (isError, text) = await Call(server, "preview_key", new { style = "gradient" });
        Assert.True(isError);
        Assert.Contains("object", text);
    }

    [Fact]
    public async Task ARefusedShutdownOnAPress_ChangesNothing_AndTheModelIsToldWhy()
    {
        var (isError, text) = await Call(Server(), "set_control", new { control = "keys.4", action = "SystemShutdown" });

        Assert.True(isError);
        Assert.Contains("only accepted on a hold", text);
        Assert.Contains("keys.4:hold", text);
        Assert.DoesNotContain(_profiles.GetActiveProfile().Keys, k => k.Index == 4 && k.Action == DeckActionType.SystemShutdown);

        var (ok, _) = await Call(Server(), "set_control", new { control = "keys.4:hold", action = "SystemShutdown" });
        Assert.False(ok);
        Assert.Equal(DeckActionType.SystemShutdown, _profiles.GetActiveProfile().Keys.Single(k => k.Index == 4).Gestures!.Hold!.Action);
    }

    [Fact]
    public async Task AServiceCall_IsRefusedForTheAssistant_AndAllowedWithMorePower()
    {
        var args = new { control = "keys.5", action = "HomeAssistantCallService", parameter = "light.turn_on" };

        var (refused, text) = await Call(Server(), "set_control", args);
        Assert.True(refused);
        Assert.Contains("HomeAssistantTurnOn", text);

        var (error, _) = await Call(Server(power: true), "set_control", args);
        Assert.False(error);
    }

    [Fact]
    public async Task ClearControl_EmptiesAKey()
    {
        var server = Server();
        await Call(server, "set_control", new { control = "keys.1", action = "MediaNext" });

        var (isError, _) = await Call(server, "clear_control", new { control = "keys.1" });

        Assert.False(isError);
        Assert.Equal(DeckActionType.None, _profiles.GetActiveProfile().Keys.Single(k => k.Index == 1).Action);
    }

    [Fact]
    public async Task PreviewKey_ReturnsAnImageTheModelCanLookAt_AndChangesNothing()
    {
        var server = Server();
        string before = _profiles.ExportProfileToJson(ActiveId);

        var answer = await Ask(server, "tools/call", new { name = "preview_key", arguments = new { control = "keys.4", action = "MediaPlayPause", title = "Play", background = "#112233", text_color = "#ffffff" } });
        var result = answer["result"]!.AsObject();

        Assert.False(result["isError"]!.GetValue<bool>());
        var image = result["content"]![0]!.AsObject();
        Assert.Equal("image", image["type"]!.GetValue<string>());
        Assert.Equal("image/png", image["mimeType"]!.GetValue<string>());
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, Convert.FromBase64String(image["data"]!.GetValue<string>())[..4]);
        Assert.Contains("Nothing was saved", result["content"]![1]!["text"]!.GetValue<string>());

        Assert.Equal(before, _profiles.ExportProfileToJson(ActiveId));
    }

    [Fact]
    public async Task PreviewKey_RefusesWhatAWriteWouldRefuse_AndSaysWhy()
    {
        var server = Server();

        // an assistant may not put "shut down" on a plain press: the preview must not show it as if it were fine
        var (error, text) = await Call(server, "preview_key", new { control = "keys.0", action = "SystemShutdown" });

        Assert.True(error);
        Assert.Contains("keys.0:hold", text);
    }

    [Fact]
    public async Task SetLights_ReachesTheApp_AndABadModeIsExplained()
    {
        var server = Server();

        var (ok, _) = await Call(server, "set_lights", new { mode = "color", color = "#ff8800" });
        var (bad, text) = await Call(server, "set_lights", new { mode = "disco" });

        Assert.False(ok);
        Assert.Equal((LightsMode.Color, "#ff8800"), Assert.Single(_host.Lights));
        Assert.True(bad);
        Assert.Contains("not known", text);
    }

    [Fact]
    public async Task ListActions_ShowsTheLimits_AndCanBeSearched()
    {
        var (_, all) = await Call(Server(), "list_actions");
        var (_, some) = await Call(Server(), "list_actions", new { search = "shutdown" });
        var (_, server) = await Call(Server(), "list_actions", new { search = "JetKvmReset" });

        Assert.Contains("HomeAssistantCallService", all);
        Assert.Contains("only on a hold", some);
        Assert.Contains("only on a hold", server);
        Assert.DoesNotContain("MediaNext", some);
        Assert.DoesNotContain("StreamDeckPluginAction", all);
    }

    // ── connection ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EveryToolCall_ReadsThePortAndTokenAgain()
    {
        var server = Server();

        await Call(server, "list_modules");
        await Call(server, "list_modules");
        await Call(server, "list_profiles");

        Assert.Equal(3, _connects);
    }

    [Fact]
    public async Task WhenTheAppIsNotRunning_TheToolSaysSo_InsteadOfFailing()
    {
        var server = new McpServer(() => throw new MasterHubNotRunningException("MasterHub is not running (no port file)."));

        var (isError, text) = await Call(server, "list_profiles");

        Assert.True(isError);
        Assert.Contains("not running", text);
    }

    [Fact]
    public async Task TheCliRunsTheServer_OnItsInputAndOutput()
    {
        var input = new StringReader("""{"jsonrpc":"2.0","id":7,"method":"ping"}""" + "\n");
        var output = new StringWriter();
        var runner = new CliRunner(input: input, connectAssistant: () => new LocalApiClient(ApiConnection.Read(_dir, _protection), assistant: "assistant"));

        int code = await runner.RunAsync(new[] { "--mcp" }, output, new StringWriter());

        Assert.Equal(0, code);
        Assert.Equal(7, JsonNode.Parse(output.ToString().Trim())!["id"]!.GetValue<int>());
    }
}
