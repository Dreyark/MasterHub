using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.Core.Tests;

/// <summary>T-04: the loopback API on an ephemeral port – authentication, browser/DNS-rebinding defences, limits, all-or-nothing writes.</summary>
public sealed class LocalApiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_api_" + Guid.NewGuid().ToString("N"));
    private readonly ProfileService _profiles;
    private readonly LocalApiServer _server;
    private readonly HttpClient _http = new();
    private readonly FakeHost _host = new();

    private sealed class FakeProtection : ISecretProtectionService
    {
        public bool IsProtected(string? value) => value?.StartsWith("enc:v1:") == true;
        public string? Protect(string? plainText) => string.IsNullOrEmpty(plainText) || IsProtected(plainText) ? plainText : "enc:v1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        public string? Unprotect(string? cipherText) => IsProtected(cipherText) ? Encoding.UTF8.GetString(Convert.FromBase64String(cipherText!["enc:v1:".Length..])) : cipherText;
    }

    private sealed class FakeHost : ILocalApiHost
    {
        public List<string> Activated { get; } = new();
        public int Flushes { get; private set; }
        public List<string> Changed { get; } = new();
        public bool ActivateProfile(string profileId) { Activated.Add(profileId); return true; }
        public void FlushActiveProfile() => Flushes++;
        public void ProfileChanged(string profileId) => Changed.Add(profileId);
    }

    public LocalApiTests()
    {
        _profiles = new ProfileService(_dir, new FakeProtection());
        _server = new LocalApiServer(_profiles, new FakeProtection(), options: new LocalApiOptions
        {
            PreferredPort = 0,           // ephemeral
            BaseDirectory = _dir,
            MaxBodyBytes = 4096
        })
        { Host = _host };
        _server.Start();
    }

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Url(string path) => $"http://127.0.0.1:{_server.Port}{path}";

    private HttpRequestMessage Request(HttpMethod method, string path, string? json = null, bool auth = true)
    {
        var request = new HttpRequestMessage(method, Url(path));
        if (auth) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _server.Token);
        if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return request;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> Send(HttpRequestMessage request)
    {
        using var response = await _http.SendAsync(request);
        string text = await response.Content.ReadAsStringAsync();
        JsonElement body = default;
        if (!string.IsNullOrWhiteSpace(text)) body = JsonDocument.Parse(text).RootElement.Clone();
        return (response.StatusCode, body);
    }

    [Fact]
    public async Task APictureAddedThroughTheApi_GoesOnAKey_AndAPathDoesNot()
    {
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 4 4'><circle cx='2' cy='2' r='2'/></svg>";
        var added = await Send(Request(HttpMethod.Post, "/api/images", JsonSerializer.Serialize(new { source = svg })));
        Assert.Equal(HttpStatusCode.OK, added.Status);
        string id = added.Body.GetProperty("image").GetString()!;

        async Task<HttpStatusCode> Set(string image) => (await Send(Request(HttpMethod.Post, "/api/profiles/default/controls",
            JsonSerializer.Serialize(new { controls = new[] { new { control = "keys.3", image, imagePath = @"C:\secret.png" } } })))).Status;

        Assert.Equal((HttpStatusCode)422, await Set(@"C:\secret.png"));
        Assert.Equal(HttpStatusCode.OK, await Set(id));
        string path = _profiles.GetActiveProfile().Keys.Single(k => k.Index == 3).ImagePath;
        Assert.Equal(Path.Combine(_dir, "images", "assistant", id), path);

        Assert.Equal(HttpStatusCode.OK, await Set("none"));
        Assert.Equal("", _profiles.GetActiveProfile().Keys.Single(k => k.Index == 3).ImagePath);
        Assert.Equal((HttpStatusCode)422, (await Send(Request(HttpMethod.Post, "/api/images", "{}"))).Status);
    }

    // ── authentication & browser defences ──────────────────────────────────────────────────

    [Fact]
    public async Task MissingOrWrongToken_Is401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(Request(HttpMethod.Get, "/api/state", auth: false))).Status);

        var wrong = Request(HttpMethod.Get, "/api/state", auth: false);
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not-the-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(wrong)).Status);

        var basic = Request(HttpMethod.Get, "/api/state", auth: false);
        basic.Headers.Authorization = new AuthenticationHeaderValue("Basic", _server.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(basic)).Status);
    }

    [Fact]
    public async Task OriginHeader_Is403_EvenWithAValidToken()
    {
        var request = Request(HttpMethod.Get, "/api/state");
        request.Headers.Add("Origin", "https://evil.example.com");
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(request)).Status);
    }

    [Fact]
    public async Task ForeignHost_IsRejected()
    {
        var request = Request(HttpMethod.Get, "/api/state");
        request.Headers.Host = "evil.example.com";
        var status = (await Send(request)).Status;

        // http.sys answers 400 before our own 403 check can run; either way the request never reaches a handler.
        Assert.True(status is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden, $"was {status}");
    }

    [Fact]
    public async Task OversizeBody_Is413_AndNonJson_Is415()
    {
        var big = Request(HttpMethod.Post, "/api/profiles/default/controls", new string(' ', 8000));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Send(big)).Status);

        var text = Request(HttpMethod.Post, "/api/profiles/default/controls");
        text.Content = new StringContent("hello", Encoding.UTF8, "text/plain");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Send(text)).Status);
    }

    [Fact]
    public async Task UnknownRoute_Is404_AndWrongMethod_Is405()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Request(HttpMethod.Get, "/api/nope"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(Request(HttpMethod.Get, "/api/profiles/missing"))).Status);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Send(Request(HttpMethod.Delete, "/api/profiles"))).Status);
    }

    // ── files ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void PortAndTokenFiles_AreWritten_TokenIsProtected_AndRemovedOnDispose()
    {
        string portFile = Path.Combine(_dir, "api-port");
        string tokenFile = Path.Combine(_dir, "api-token");

        Assert.Equal(_server.Port.ToString(), File.ReadAllText(portFile));
        string stored = File.ReadAllText(tokenFile);
        Assert.StartsWith("enc:v1:", stored);
        Assert.DoesNotContain(_server.Token, stored);
        Assert.Equal(_server.Token, new FakeProtection().Unprotect(stored));
        Assert.True(_server.Token.Length >= 43); // 32 random bytes, base64url

        _server.Dispose();

        Assert.False(File.Exists(portFile));
        Assert.False(File.Exists(tokenFile));
        Assert.False(_server.IsRunning);
    }

    // ── reading ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task State_ListsProfilesAndTheActiveOne()
    {
        var (status, body) = await Send(Request(HttpMethod.Get, "/api/state"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("default", body.GetProperty("activeProfileId").GetString());
        Assert.Equal(1, body.GetProperty("profiles").GetArrayLength());
    }

    [Fact]
    public async Task ProfileDetails_NeverContainCredentials()
    {
        var profile = _profiles.GetActiveProfile();
        profile.ObsPassword = "super-secret";
        profile.TwitchOAuthToken = "oauth:secret";
        _profiles.SaveProfile(profile);

        using var response = await _http.SendAsync(Request(HttpMethod.Get, "/api/profiles/default"));
        string text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("super-secret", text);
        Assert.DoesNotContain("oauth:secret", text);
    }

    [Fact]
    public async Task ModulesAndControls_WorkWithoutHardware()
    {
        var (s1, modules) = await Send(Request(HttpMethod.Get, "/api/modules"));
        var (s2, controls) = await Send(Request(HttpMethod.Get, "/api/controls"));

        Assert.Equal(HttpStatusCode.OK, s1);
        Assert.False(modules.GetProperty("keys").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, s2);
    }

    [Fact]
    public async Task Activate_GoesThroughTheHost()
    {
        var created = _profiles.CreateProfile("Second", setAsActive: false);

        var (status, _) = await Send(Request(HttpMethod.Post, $"/api/profiles/{created.Id}/activate", "{}"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(new[] { created.Id }, _host.Activated);
    }

    // ── writing: all-or-nothing ─────────────────────────────────────────────────────────────

    private string ControlsJson(params string[] controls) => "{\"controls\":[" + string.Join(",", controls) + "]}";

    [Fact]
    public async Task ValidWrite_ChangesTheKey_TakesASnapshot_AndNotifiesTheHost()
    {
        var (status, body) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson(
            """{"control":"keys.3","action":"MediaPlayPause","title":"Play","backgroundColorHex":"#112233"}""",
            """{"control":"keys.4","action":"Hotkey","parameter":"Ctrl+Shift+M","title":"A very long label"}""")));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, body.GetProperty("changed").GetInt32());
        Assert.Equal(1, body.GetProperty("warnings").GetArrayLength()); // long title: warning, not failure

        var profile = _profiles.GetAllProfiles().Single();
        var key = profile.Keys.Single(k => k.Index == 3);
        Assert.Equal(DeckActionType.MediaPlayPause, key.Action);
        Assert.Equal("Play", key.CustomTitle);
        Assert.Equal("#112233", key.BackgroundColorHex);
        Assert.Equal(DeckActionType.MediaPlayPause, profile.Pages[0].Keys.Single(k => k.Index == 3).Action);

        Assert.Contains(_profiles.Backups.List(), b => b.Reason == "before-replace");
        Assert.True(_host.Flushes >= 1);
        Assert.Equal(new[] { "default" }, _host.Changed);
    }

    [Fact]
    public async Task OneInvalidChange_RejectsEverything_AndReportsAllErrors()
    {
        var before = JsonSerializer.Serialize(_profiles.GetAllProfiles().Single().Keys);

        var (status, body) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson(
            """{"control":"keys.0","action":"MediaNext"}""",                       // fine
            """{"control":"keys.99","action":"MediaNext"}""",                      // bad id
            """{"control":"keys.1","action":"NoSuchAction"}""",                    // bad action
            """{"control":"keys.2","action":"Hotkey","parameter":"Ctrl+"}""",      // bad hotkey
            """{"control":"keys.5","action":"MediaNext","backgroundColorHex":"red"}""", // bad colour
            """{"control":"sliders.0","action":"MediaNext"}""",                    // no fader target
            """{"control":"keys.0","action":"MediaStop"}""")));                    // duplicate

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(body.GetProperty("errors").GetArrayLength() >= 6);
        Assert.Equal(before, JsonSerializer.Serialize(_profiles.GetAllProfiles().Single().Keys)); // nothing changed
        Assert.DoesNotContain(_profiles.Backups.List(), b => b.Reason == "before-replace");
        Assert.Empty(_host.Changed);
    }

    [Fact]
    public async Task Faders_Rollers_Knobs_AndTheDial_CanBeSetAndCleared()
    {
        var (status, body) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson(
            """{"control":"faders.1","action":"Process","parameter":"Spotify","color":"#112233"}""",
            """{"control":"rollers.0","action":"ScrollVertical"}""",
            """{"control":"knobs.0","action":"Modes","parameter":"MasterVolume, MediaTrack","brightness":40}""",
            """{"control":"knobs.0:press","action":"MasterMute"}""",
            """{"control":"knobs.0:hold","action":"MicMute"}""",
            """{"control":"dial","action":"MasterVolume","color":"#445566"}""",
            """{"control":"dial:double","action":"MediaPlayPause"}""")));
        Assert.True(status == HttpStatusCode.OK, body.ToString());

        var profile = _profiles.GetAllProfiles().Single();
        var fader = profile.Sliders.Single(s => s.Index == 1);
        Assert.Equal(MasterHub.Core.Audio.AudioTargetType.Process, fader.TargetType);
        Assert.Equal("Spotify", fader.TargetProcessName);
        Assert.Equal(("#112233", 100), (fader.ColorHex, fader.Brightness));          // a colour lights a dark LED
        Assert.Equal(RollerActionType.ScrollVertical, profile.Rollers.Single(r => r.Index == 0).Action);
        var knob = profile.Knobs.Single(k => k.Index == 0);
        Assert.Equal((RollerActionType.Modes, "MasterVolume, MediaTrack", 40), (knob.RotateAction, knob.RotateModes, knob.Brightness));
        Assert.Equal(DeckActionType.MasterMute, knob.PressAction);
        Assert.Equal(DeckActionType.MicMute, knob.Gestures!.Hold!.Action);
        Assert.Equal((RollerActionType.MasterVolume, "#445566"), (profile.Dial.RotateAction, profile.Dial.ColorHex));
        Assert.Equal(DeckActionType.MediaPlayPause, profile.Dial.Gestures!.Double!.Action);

        var (cleared, _) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson(
            """{"control":"faders.1","clear":true}""", """{"control":"knobs.0:hold","clear":true}""", """{"control":"knobs.0","clear":true}""")));
        Assert.Equal(HttpStatusCode.OK, cleared);
        profile = _profiles.GetAllProfiles().Single();
        Assert.Equal(MasterHub.Core.Audio.AudioTargetType.None, profile.Sliders.Single(s => s.Index == 1).TargetType);
        knob = profile.Knobs.Single(k => k.Index == 0);
        Assert.Equal(RollerActionType.None, knob.RotateAction);
        Assert.Null(knob.Gestures);
        Assert.Equal(DeckActionType.MasterMute, knob.PressAction);                  // only what was named is cleared
    }

    [Theory]
    [InlineData("""{"control":"faders.5","action":"MasterPlayback"}""")]
    [InlineData("""{"control":"faders.0:press","action":"MediaNext"}""")]
    [InlineData("""{"control":"faders.0","action":"Process"}""")]
    [InlineData("""{"control":"rollers.0","action":"MasterVolume","color":"#112233"}""")]
    [InlineData("""{"control":"knobs.0","action":"Modes","parameter":"MasterVolume"}""")]
    [InlineData("""{"control":"knobs.0:press","action":"TimerCountdown"}""")]
    [InlineData("""{"control":"dial","brightness":0}""")]
    [InlineData("""{"control":"dial","action":"MasterVolume","page":1}""")]
    [InlineData("""{"control":"knobs.0","action":"MasterVolume","title":"Vol"}""")]
    [InlineData("""{"control":"keys.0","action":"MediaNext","color":"#112233"}""")]
    public async Task WhatAControlCannotDo_IsRefused(string change)
    {
        var (status, _) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson(change)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
    }

    [Fact]
    public void AnAssistant_PutsShutDownOnlyOnAHold_AlsoOnKnobs()
    {
        var press = ProfileValidator.Validate(new List<ControlChange> { new() { Control = "knobs.1:press", Action = "SystemShutdown" } }, limits: new AssistantLimits());
        Assert.Contains("'knobs.1:hold'", Assert.Single(press.Errors));

        var hold = ProfileValidator.Validate(new List<ControlChange> { new() { Control = "knobs.1:hold", Action = "SystemShutdown" } }, limits: new AssistantLimits());
        Assert.True(hold.IsValid);
    }

    [Fact]
    public async Task Clear_EmptiesAKey_AndIsNotCombinableWithAnAction()
    {
        await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson("""{"control":"keys.7","action":"MediaNext","title":"Next"}""")));
        var (cleared, _) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson("""{"control":"keys.7","clear":true}""")));
        Assert.Equal(HttpStatusCode.OK, cleared);
        Assert.Equal(DeckActionType.None, _profiles.GetAllProfiles().Single().Keys.Single(k => k.Index == 7).Action);

        var (both, _) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", ControlsJson("""{"control":"keys.7","clear":true,"action":"MediaNext"}""")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, both);
    }

    [Fact]
    public async Task MalformedJson_Is400()
    {
        var (status, _) = await Send(Request(HttpMethod.Post, "/api/profiles/default/controls", "{ not json"));
        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    // ── validator on its own ───────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Ctrl+Shift+M", true)]
    [InlineData("Win+D", true)]
    [InlineData("F5", true)]
    [InlineData("Ctrl+", false)]
    [InlineData("Ctrl+Alt", false)]
    [InlineData("", false)]
    [InlineData("Foo+M", false)]
    public void Hotkeys_AreChecked(string text, bool expected) => Assert.Equal(expected, ProfileValidator.IsParseableHotkey(text));

    [Theory]
    [InlineData("keys.0", 0)]
    [InlineData("keys.14", 14)]
    [InlineData("keys.15", null)]
    [InlineData("keys.-1", null)]
    [InlineData("key.1", null)]
    public void KeyIds_AreParsed(string id, int? expected) => Assert.Equal(expected, ProfileValidator.ParseKeyIndex(id));

    [Fact]
    public async Task Server_StopsCleanly_AndAcceptsRestartOnAFreePort()
    {
        _server.Stop();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => _http.GetAsync(Url("/api/state")));
        _server.Start();
        Assert.True(_server.IsRunning);
        Assert.Equal(HttpStatusCode.OK, (await Send(Request(HttpMethod.Get, "/api/state"))).Status);
    }

    // ── style (T-21) ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AStyle_ChangesOnlyWhatItNames_AndGoesAwayWithItsLastPart()
    {
        var profile = new ProfileModel();
        KeyStyleModel? Set(KeyStyleChange style)
        {
            var change = new[] { new ControlChange { Control = "keys.2", Style = style } };
            Assert.Empty(ProfileValidator.Validate(change).Errors);
            ProfileValidator.Apply(profile, change);
            Assert.Equal(JsonSerializer.Serialize(profile.Keys.Single(k => k.Index == 2).Style), JsonSerializer.Serialize(profile.Pages[0].Keys.Single(k => k.Index == 2).Style));
            return profile.Keys.Single(k => k.Index == 2).Style;
        }

        Set(new KeyStyleChange { Background = "glass", Pattern = "Dots", Badge = "2" });
        var style = Set(new KeyStyleChange { Frame = "#00ff00", Badge = "" })!;

        Assert.Equal((KeyBackgroundStyle.Glass, KeyPatternKind.Dots, "#00ff00", ""), (style.Background, style.Pattern, style.FrameColorHex, style.BadgeText));
        Assert.Null(Set(new KeyStyleChange { Background = "flat", Pattern = "none", Frame = "none" }));
    }

    [Fact]
    public void ClearingAKey_TakesItsStyleToo()
    {
        var profile = new ProfileModel();
        ProfileValidator.Apply(profile, new[] { new ControlChange { Control = "keys.0", Action = "MediaNext", Style = new KeyStyleChange { Badge = "1" } } });
        ProfileValidator.Apply(profile, new[] { new ControlChange { Control = "keys.0", Clear = true } });

        Assert.True(MasterHub.Core.Editing.KeyEditing.IsEmpty(profile.Keys.Single(k => k.Index == 0)));
    }

    [Fact]
    public void AWrongStyle_IsRefused_WithTheRightNames()
    {
        string Errors(ControlChange change) => string.Join("\n", ProfileValidator.Validate(new[] { change }).Errors);

        Assert.Contains("Gradient", Errors(new ControlChange { Control = "keys.0", Style = new KeyStyleChange { Background = "shiny" } }));
        Assert.Contains("Stripes", Errors(new ControlChange { Control = "keys.0", Style = new KeyStyleChange { Pattern = "2" } }));
        Assert.Contains("style.frame", Errors(new ControlChange { Control = "keys.0", Style = new KeyStyleChange { Frame = "red" } }));
        Assert.Contains("style.badge", Errors(new ControlChange { Control = "keys.0", Style = new KeyStyleChange { Badge = "LIVE" } }));
        Assert.Contains("empty", Errors(new ControlChange { Control = "keys.0", Style = new KeyStyleChange() }));
        Assert.Contains("belongs to keys", Errors(new ControlChange { Control = "faders.0", Action = "MasterPlayback", Style = new KeyStyleChange { Badge = "1" } }));
        Assert.Contains("tap binding", Errors(new ControlChange { Control = "keys.0:hold", Action = "MediaNext", Style = new KeyStyleChange { Badge = "1" } }));
        Assert.Contains("'clear'", Errors(new ControlChange { Control = "keys.0", Clear = true, Style = new KeyStyleChange { Badge = "1" } }));
    }

    [Fact]
    public void ThePreview_DrawsTheStyle()
    {
        var plain = KeyPreview.Render(new ControlChange { Action = "MediaNext", BackgroundColorHex = "#2050a0" }).Png;
        var styled = KeyPreview.Render(new ControlChange { Action = "MediaNext", BackgroundColorHex = "#2050a0", Style = new KeyStyleChange { Pattern = "checks" } }).Png;

        Assert.NotEqual(plain, styled);
    }

    [Fact]
    public void ATurnThatMovesAMixerSource_NeedsItsName_OnEveryTurningControl()
    {
        Assert.Contains("mixer", string.Join("\n", ProfileValidator.Validate(new[] { new ControlChange { Control = "knobs.1", Action = "ObsSourceVolume" } }).Errors));

        var profile = new ProfileModel();
        var changes = new[] { "knobs.1", "rollers.0", "dial" }.Select(c => new ControlChange { Control = c, Action = "ObsSourceVolume", Parameter = "Mic/Aux" }).ToArray();
        Assert.Empty(ProfileValidator.Validate(changes).Errors);
        ProfileValidator.Apply(profile, changes);
        Assert.Equal("Mic/Aux", profile.Knobs.Single(k => k.Index == 1).RotateModes);
        Assert.Equal("Mic/Aux", profile.Rollers.Single(r => r.Index == 0).Parameter);
        Assert.Equal("Mic/Aux", profile.Dial.RotateModes);

        ProfileValidator.Apply(profile, new[] { new ControlChange { Control = "rollers.0", Action = "MasterVolume" } });
        Assert.Equal("", profile.Rollers.Single(r => r.Index == 0).Parameter);
    }

    [Fact]
    public void AMixerFader_NeedsTheNameOfItsSource()
    {
        Assert.Contains("mixer", string.Join("\n", ProfileValidator.Validate(new[] { new ControlChange { Control = "faders.1", Action = "ObsSource" } }).Errors));

        var profile = new ProfileModel();
        var change = new[] { new ControlChange { Control = "faders.1", Action = "StreamlabsSource", Parameter = "Mic/Aux" } };
        Assert.Empty(ProfileValidator.Validate(change).Errors);
        ProfileValidator.Apply(profile, change);

        var fader = profile.Sliders.Single(s => s.Index == 1);
        Assert.Equal((MasterHub.Core.Audio.AudioTargetType.StreamlabsSource, "Mic/Aux", "Streamlabs: Mic/Aux"), (fader.TargetType, fader.TargetProcessName, fader.DisplayTarget));
    }

    // ── POST /api/preview ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Preview_DrawsTheKey_AsA72PixelPng_WithoutSavingAnything()
    {
        var before = _profiles.GetActiveProfile();
        string beforeJson = _profiles.ExportProfileToJson(before.Id);

        var (status, body) = await Send(Request(HttpMethod.Post, "/api/preview",
            """{"control":"keys.2","action":"MediaPlayPause","title":"Play","backgroundColorHex":"#223344","textColorHex":"#ffffff"}"""));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("png", body.GetProperty("format").GetString());
        Assert.Equal(72, body.GetProperty("width").GetInt32());
        byte[] png = Convert.FromBase64String(body.GetProperty("data").GetString()!);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);

        using var bitmap = SkiaSharp.SKBitmap.Decode(png);
        Assert.Equal(72, bitmap.Width);
        Assert.Equal(72, bitmap.Height);
        Assert.True(body.GetProperty("hardwareBytes").GetInt32() > 100);

        Assert.Equal(beforeJson, _profiles.ExportProfileToJson(before.Id));   // a preview never writes
        Assert.Empty(_host.Changed);
    }

    [Fact]
    public async Task Preview_ShowsTheColourAndTheLabelYouAskedFor()
    {
        async Task<SkiaSharp.SKBitmap> Draw(string json)
        {
            var (status, body) = await Send(Request(HttpMethod.Post, "/api/preview", json));
            Assert.Equal(HttpStatusCode.OK, status);
            return SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(body.GetProperty("data").GetString()!));
        }

        using var red = await Draw("""{"action":"MediaPlayPause","backgroundColorHex":"#ff0000"}""");
        using var blue = await Draw("""{"action":"MediaPlayPause","backgroundColorHex":"#0000ff"}""");

        var corner = red.GetPixel(10, 10);
        Assert.True(corner.Red > 200 && corner.Blue < 60, "a red key is red inside its frame");
        var other = blue.GetPixel(10, 10);
        Assert.True(other.Blue > 200 && other.Red < 60, "a blue key is blue inside its frame");
    }

    [Fact]
    public async Task Preview_UsesTheSameValidationAsAWrite_AndDrawsNothingWhenItFails()
    {
        foreach (string json in new[]
        {
            """{"action":"NoSuchAction"}""",
            """{"action":"MediaPlayPause","backgroundColorHex":"red"}""",
            """{"control":"keys.99","action":"MediaPlayPause"}""",
            """{"control":"keys.0","clear":true}""",
        })
        {
            var (status, body) = await Send(Request(HttpMethod.Post, "/api/preview", json));
            Assert.Equal((HttpStatusCode)422, status);
            Assert.True(body.GetProperty("errors").GetArrayLength() > 0, json);
            Assert.False(body.TryGetProperty("data", out _));
        }

        Assert.Equal((HttpStatusCode)400, (await Send(Request(HttpMethod.Post, "/api/preview", "{ not json"))).Status);
    }

    [Fact]
    public async Task Preview_NeedsTheTokenAndPost()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(Request(HttpMethod.Post, "/api/preview", "{}", auth: false))).Status);
        Assert.Equal((HttpStatusCode)405, (await Send(Request(HttpMethod.Get, "/api/preview"))).Status);
    }
}
