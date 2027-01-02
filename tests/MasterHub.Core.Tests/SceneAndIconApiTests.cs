using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MasterHub.Cli;
using MasterHub.Cli.Mcp;
using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using SkiaSharp;

namespace MasterHub.Core.Tests;

/// <summary>The living deck (T-23) and the icons of the library (T-21) through the local API, the CLI and the MCP server.</summary>
public sealed class SceneAndIconApiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_scene_api_" + Guid.NewGuid().ToString("N"));
    private readonly FakeProtection _protection = new();
    private readonly ProfileService _profiles;
    private readonly LocalApiServer _server;
    private readonly LocalApiClient _client;
    private readonly FakeHost _host = new();

    private sealed class FakeProtection : ISecretProtectionService
    {
        public bool IsProtected(string? value) => value?.StartsWith("enc:v1:") == true;
        public string? Protect(string? plainText) => string.IsNullOrEmpty(plainText) || IsProtected(plainText) ? plainText : "enc:v1:" + Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        public string? Unprotect(string? cipherText) => IsProtected(cipherText) ? Encoding.UTF8.GetString(Convert.FromBase64String(cipherText!["enc:v1:".Length..])) : cipherText;
    }

    private sealed class FakeHost : ILocalApiHost
    {
        public List<string> Changed { get; } = new();
        public bool ActivateProfile(string profileId) => true;
        public void FlushActiveProfile() { }
        public void ProfileChanged(string profileId) => Changed.Add(profileId);
    }

    public SceneAndIconApiTests()
    {
        _profiles = new ProfileService(_dir, _protection);
        var profile = Active;
        profile.Pages = new() { KeyPageModel.Create(0), KeyPageModel.Create(1), KeyPageModel.Create(2) };
        _profiles.SaveProfile(profile);
        _server = new LocalApiServer(_profiles, _protection, options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = _dir }) { Host = _host };
        _server.Start();
        _client = new LocalApiClient(ApiConnection.Read(_dir, _protection));
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private ProfileModel Active => _profiles.GetActiveProfile();
    private string Saved => JsonSerializer.Serialize(Active);
    private Task<SceneResult> Scene(SceneRequest request) => _client.SetSceneAsync(Active.Id, request);
    private Task Key(ControlChange change) => _client.SetControlsAsync(Active.Id, new[] { change });

    private async Task<(int Code, string Out, string Err)> Cli(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        int code = await new CliRunner(() => new LocalApiClient(ApiConnection.Read(_dir, _protection))).RunAsync(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private async Task<(bool IsError, JsonArray Content)> Tool(string name, object arguments)
    {
        var server = new McpServer(() => new LocalApiClient(ApiConnection.Read(_dir, _protection), assistant: "assistant"));
        string request = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name, arguments } });
        var result = JsonNode.Parse((await server.HandleAsync(request))!)!["result"]!;
        return (result["isError"]!.GetValue<bool>(), result["content"]!.AsArray());
    }

    private static string TextOf(JsonArray content) => content.Last()!["text"]!.GetValue<string>();

    // ── the living deck ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AScene_GoesOnOnePage_OrOnTheWholeProfile()
    {
        Assert.Equal(1, (await Scene(new() { Page = 2, Kind = "rain", Color = "#112233", Speed = 150, Density = 50, Ripples = false, LightsFollow = true })).Pages);

        var pages = Active.Pages;
        Assert.Equal(new[] { DeckWallpaperMode.PerKey, DeckWallpaperMode.Scene, DeckWallpaperMode.PerKey }, pages.Select(p => p.WallpaperMode));
        var scene = pages[1].Scene!;
        Assert.Equal((DeckSceneKind.Rain, "#112233", 150, 50, false, true), (scene.Kind, scene.ColorHex, scene.Speed, scene.Density, scene.Ripples, scene.LightsFollow));
        Assert.Equal(DeckWallpaperMode.PerKey, Active.WallpaperMode);

        Assert.Equal(3, (await Scene(new() { Kind = "Snow" })).Pages);
        Assert.All(Active.Pages, p => Assert.Equal((DeckWallpaperMode.Scene, DeckSceneKind.Snow), (p.WallpaperMode, p.Scene!.Kind)));
        Assert.Equal(DeckSceneKind.Snow, Active.Scene!.Kind);   // the profile keeps page 1 twice
        Assert.Equal("", Active.Pages[1].Scene!.ColorHex);      // chosen for the rain
        Assert.Equal(150, Active.Pages[1].Scene!.Speed);
        Assert.Equal(2, _host.Changed.Count);
        Assert.NotEmpty(_profiles.Backups.List());
    }

    [Fact]
    public async Task WithoutAKind_OnlyTheScenesThatAreThereChange()
    {
        await Scene(new() { Page = 1, Kind = "waves", Color = "#445566" });
        await Scene(new() { Page = 3, Kind = "stars" });

        Assert.Equal(2, (await Scene(new() { Speed = 200 })).Pages);
        Assert.Equal((DeckSceneKind.Waves, 200, "#445566"), (Active.Pages[0].Scene!.Kind, Active.Pages[0].Scene!.Speed, Active.Pages[0].Scene!.ColorHex));
        Assert.Equal((DeckSceneKind.Stars, 200), (Active.Pages[2].Scene!.Kind, Active.Pages[2].Scene!.Speed));
        Assert.Null(Active.Pages[1].Scene);

        await Scene(new() { Page = 1, Color = "none" });
        Assert.Equal("", Active.Pages[0].Scene!.ColorHex);

        var refused = await Assert.ThrowsAsync<ApiException>(() => Scene(new() { Page = 2, Speed = 90 }));
        Assert.Contains("give 'kind'", refused.Errors.Single());
    }

    [Fact]
    public async Task APreset_StandsInForTheKind_AndCanBeChangedForThePage()
    {
        var none = await Assert.ThrowsAsync<ApiException>(() => Scene(new() { Preset = "calm" }));
        Assert.Contains("none is saved", none.Errors.Single());
        Assert.True(_profiles.SaveScenePreset("Calm", new DeckSceneModel { Kind = DeckSceneKind.Snow, Speed = 50, ColorHex = "#102030" }));

        await Scene(new() { Page = 2, Preset = "calm", Density = 70, FollowsLoad = true, FollowsCover = true });
        var scene = Active.Pages[1].Scene!;
        Assert.Equal((DeckSceneKind.Snow, 50, 70, "#102030", true, true), (scene.Kind, scene.Speed, scene.Density, scene.ColorHex, scene.FollowsLoad, scene.FollowsCover));
        Assert.Equal(100, _profiles.FindScenePreset("Calm")!.Scene.Density);
        Assert.False(_profiles.FindScenePreset("Calm")!.Scene.FollowsLoad);

        Assert.Contains("\"Calm\"", (await Assert.ThrowsAsync<ApiException>(() => Scene(new() { Preset = "wild" }))).Errors.Single());
        Assert.Contains("not both", (await Assert.ThrowsAsync<ApiException>(() => Scene(new() { Preset = "calm", Kind = "rain" }))).Errors.Single());

        var (code, _, err) = await Cli("scene", "--preset", "Calm", "--page", "3", "--load", "on", "--cover", "off");
        Assert.True(code == 0, err);
        Assert.Equal((DeckSceneKind.Snow, true, false), (Active.Pages[2].Scene!.Kind, Active.Pages[2].Scene!.FollowsLoad, Active.Pages[2].Scene!.FollowsCover));

        Assert.False((await Tool("set_scene", new { preset = "calm", page = 1, follows_cover = true })).IsError);
        Assert.Equal((DeckSceneKind.Snow, true), (Active.Pages[0].Scene!.Kind, Active.Pages[0].Scene!.FollowsCover));
        Assert.False((await Tool("set_scene", new { page = 1, follows_cover = false })).IsError);
        Assert.False(Active.Pages[0].Scene!.FollowsCover);
    }

    [Fact]
    public async Task Clear_BringsTheWallpaperBack()
    {
        var profile = Active;
        profile.WallpaperMode = profile.Pages[0].WallpaperMode = DeckWallpaperMode.PanoramicDeck;
        profile.PanoramicWallpaperPath = profile.Pages[0].PanoramicWallpaperPath = @"C:\wall.png";
        _profiles.SaveProfile(profile);
        await Scene(new() { Kind = "embers" });
        Assert.Equal(@"C:\wall.png", Active.Pages[0].PanoramicWallpaperPath);

        Assert.Equal(3, (await Scene(new() { Clear = true })).Pages);
        Assert.Equal(new[] { DeckWallpaperMode.PanoramicDeck, DeckWallpaperMode.PerKey, DeckWallpaperMode.PerKey }, Active.Pages.Select(p => p.WallpaperMode));
        Assert.Equal(DeckWallpaperMode.PanoramicDeck, Active.WallpaperMode);
        Assert.Null(Active.Scene);
        Assert.All(Active.Pages, p => Assert.Null(p.Scene));

        string before = Saved;
        Assert.Equal(0, (await Scene(new() { Clear = true })).Pages);   // nothing to take off is not an error
        Assert.Equal(before, Saved);
    }

    [Theory]
    [InlineData("{}", "nothing to change")]
    [InlineData("""{"kind":"lava"}""", "Fireflies")]                // the answer lists the right ones
    [InlineData("""{"kind":"2"}""", "is not known")]
    [InlineData("""{"kind":"rain","color":"blue"}""", "#rrggbb")]
    [InlineData("""{"kind":"rain","speed":24}""", "speed must be 25")]
    [InlineData("""{"kind":"rain","density":401}""", "density must be 25")]
    [InlineData("""{"kind":"rain","page":4}""", "page 4 does not exist")]
    [InlineData("""{"kind":"rain","page":0}""", "page 0 does not exist")]
    [InlineData("""{"clear":true,"kind":"rain"}""", "cannot be combined")]
    public async Task ABadScene_IsRefused_AndNothingChanges(string body, string expected)
    {
        string before = Saved;

        var refused = await Assert.ThrowsAsync<ApiException>(() => Scene(JsonSerializer.Deserialize<SceneRequest>(body, ApiJson.Options)!));

        Assert.Contains(expected, string.Join(' ', refused.Errors));
        Assert.Equal(before, Saved);
        Assert.Empty(_host.Changed);
    }

    [Fact]
    public async Task TheCli_SetsChangesAndTakesOffAScene()
    {
        var (code, output, error) = await Cli("scene", "aurora", "--color", "#00ffaa", "--ripples", "off", "--lights", "on", "--page", "2");
        Assert.Equal((0, ""), (code, error));
        Assert.Contains("page 2", output);
        var scene = Active.Pages[1].Scene!;
        Assert.Equal((DeckSceneKind.Aurora, "#00ffaa", false, true), (scene.Kind, scene.ColorHex, scene.Ripples, scene.LightsFollow));

        Assert.Equal(0, (await Cli("scene", "--density", "300")).Code);
        Assert.Equal(300, Active.Pages[1].Scene!.Density);

        Assert.Equal(0, (await Cli("scene", "off")).Code);
        Assert.Null(Active.Pages[1].Scene);
        Assert.Contains("no scene", (await Cli("scene", "off")).Out);
    }

    [Theory]
    [InlineData("scene")]
    [InlineData("scene", "rain", "snow")]
    [InlineData("scene", "lava")]
    [InlineData("scene", "rain", "--speed", "fast")]
    [InlineData("scene", "rain", "--ripples", "maybe")]
    [InlineData("scene", "off", "--speed", "100")]
    [InlineData("scene", "rain", "--profile", "nobody")]
    public async Task ABadSceneCommand_SaysWhy_AndChangesNothing(params string[] args)
    {
        string before = Saved;

        var (code, output, error) = await Cli(args);

        Assert.Equal((1, ""), (code, output));
        Assert.StartsWith("error:", error);
        Assert.Equal(before, Saved);
    }

    [Fact]
    public async Task TheAssistant_SetsAndTakesOffAScene_AndAWrongTypeIsSaid()
    {
        Assert.False((await Tool("set_scene", new { kind = "fireflies", page = 3, lights_follow = true })).IsError);
        Assert.Equal((DeckSceneKind.Fireflies, true), (Active.Pages[2].Scene!.Kind, Active.Pages[2].Scene!.LightsFollow));

        var (isError, content) = await Tool("set_scene", new { kind = "rain", speed = "fast" });
        Assert.True(isError);
        Assert.Contains("speed", TextOf(content));
        Assert.Equal(DeckSceneKind.Fireflies, Active.Pages[2].Scene!.Kind);

        Assert.False((await Tool("set_scene", new { clear = true })).IsError);
        Assert.Null(Active.Pages[2].Scene);
    }

    // ── icons ───────────────────────────────────────────────────────────────────────────────

    private KeyAssignmentModel KeyAt(int index, int page = 1) => Active.Pages[page - 1].Keys.Single(k => k.Index == index);

    [Fact]
    public async Task ALibraryIcon_BecomesThePictureOfTheKey_InItsColour()
    {
        await Key(new() { Control = "keys.4", Action = "MediaNext", Icon = "lucide:music", IconColor = "#ff8800" });

        var key = KeyAt(4);
        Assert.Equal(DeckActionType.MediaNext, key.Action);
        Assert.Equal("Contain", key.ImageFitMode);
        Assert.StartsWith(Path.Combine(_dir, "media"), key.ImagePath);
        Assert.Contains("#ff8800", File.ReadAllText(key.ImagePath));

        // without a colour it takes the one of the text: the new one, or the one the key has
        await Key(new() { Control = "keys.4", Icon = "LUCIDE:Music", TextColorHex = "#102030" });
        Assert.Contains("#102030", File.ReadAllText(KeyAt(4).ImagePath));
        Assert.Equal(DeckActionType.MediaNext, KeyAt(4).Action);
        await Key(new() { Control = "keys.4", Icon = "lucide:star" });
        Assert.Contains("#102030", File.ReadAllText(KeyAt(4).ImagePath));

        await Key(new() { Control = "keys.4", Icon = "none" });
        Assert.Equal("", KeyAt(4).ImagePath);
    }

    [Fact]
    public async Task AnEmoji_BecomesAPicture_AndASymbolTakesTheColour()
    {
        await Key(new() { Control = "keys.0", Icon = "emoji:\U0001F3A7", Page = 2 });
        using (var picture = SKBitmap.Decode(KeyAt(0, page: 2).ImagePath))
        {
            Assert.Equal((144, 144), (picture.Width, picture.Height));
            Assert.Equal(0, picture.GetPixel(2, 2).Alpha);   // air around it
            Assert.True(Drawn(picture).Distinct().Count() > 10, "an emoji has its own colours");
        }

        using var symbol = SKBitmap.Decode(ButtonImageRenderer.RenderEmojiPng("\u2713", "#ff0000", 144));
        var solid = Drawn(symbol).Where(c => c.Alpha == 255).ToList();
        Assert.True(solid.Count > 100);
        Assert.All(solid, c => Assert.Equal((255, 0, 0), (c.Red, c.Green, c.Blue)));
    }

    private static List<SKColor> Drawn(SKBitmap picture) => picture.Pixels.Where(p => p.Alpha > 0).ToList();

    [Theory]
    [InlineData("lucide:musik-note-x", "is not in the icon library")]
    [InlineData("lucide:musi", "lucide:music")]                       // what was probably meant
    [InlineData("music", "lucide:music")]
    [InlineData(@"C:\Windows\win.ini", "is not an icon")]
    [InlineData(@"lucide:..\..\api-token", "is not in the icon library")]
    [InlineData("file:///c:/x.png", "is not an icon")]
    [InlineData("emoji:", "is not an icon")]
    [InlineData("emoji:A", "one single emoji")]
    [InlineData("emoji:\U0001F1F5\U0001F1F1", "one single emoji")]   // a flag is two characters
    public async Task WhatIsNotAnIcon_IsRefused_AndNothingChanges(string icon, string expected)
    {
        string before = Saved;

        var refused = await Assert.ThrowsAsync<ApiException>(() => Key(new() { Control = "keys.0", Icon = icon }));

        Assert.Contains(expected, string.Join(' ', refused.Errors));
        Assert.Equal(before, Saved);
        Assert.False(Directory.Exists(Path.Combine(_dir, "media")));
    }

    [Fact]
    public void AnIcon_BelongsToAKey_AndIsItsOnlyPicture()
    {
        static bool Valid(ControlChange c) => ProfileValidator.Validate(new[] { c }).IsValid;

        Assert.True(Valid(new() { Control = "keys.0", Icon = "lucide:music" }));
        Assert.False(Valid(new() { Control = "keys.0", Icon = "lucide:music", Image = "none" }));
        Assert.False(Valid(new() { Control = "keys.0", Icon = "lucide:music", Clear = true }));
        Assert.False(Valid(new() { Control = "keys.0", Icon = "lucide:music", IconColor = "red" }));
        Assert.False(Valid(new() { Control = "keys.0", Title = "x", IconColor = "#ff0000" }));
        Assert.False(Valid(new() { Control = "keys.0:hold", Action = "MediaNext", Icon = "lucide:music" }));
        Assert.False(Valid(new() { Control = "knobs.0", Action = "MasterVolume", Icon = "lucide:music" }));
    }

    [Fact]
    public async Task TheCli_PutsAnIconOnAKey()
    {
        var (code, _, error) = await Cli("key", "3", "--icon", "lucide:music", "--icon-color", "#00ff00");
        Assert.Equal((0, ""), (code, error));
        Assert.Contains("#00ff00", File.ReadAllText(KeyAt(2).ImagePath));

        Assert.Contains("--icon-color belongs to --icon", (await Cli("key", "3", "--label", "x", "--icon-color", "#00ff00")).Err);
        Assert.Contains("lucide:", (await Cli("key", "3", "--icon", "music")).Err);
    }

    [Fact]
    public async Task TheAssistant_FindsAnIcon_LooksAtIt_AndPutsItOnAKey()
    {
        var (_, found) = await Tool("list_icons", new { search = "music" });
        string icon = TextOf(found).Split('\n')[0];
        Assert.Equal("lucide:music", icon);
        Assert.Contains("No icon matches", TextOf((await Tool("list_icons", new { search = "qqzzxx" })).Content));
        Assert.True((await Tool("list_icons", new { })).IsError);

        string before = Saved;
        async Task<string> Preview(object args) => (await Tool("preview_key", args)).Content[0]!["data"]!.GetValue<string>();
        string with = await Preview(new { title = "", subtitle = "", background = "#000000", icon, icon_color = "#ff0000" });
        using (var picture = SKBitmap.Decode(Convert.FromBase64String(with)))
            Assert.Contains(picture.Pixels, p => p.Red > 180 && p.Green < 80 && p.Blue < 80);
        Assert.NotEqual(with, await Preview(new { title = "", subtitle = "", background = "#000000" }));
        Assert.Equal(before, Saved);

        // the picture alone, whether the empty texts are given or not; without a picture an empty text is not the action's own
        Assert.Equal(await Preview(new { action = "MediaNext", icon }), await Preview(new { action = "MediaNext", icon, title = "", subtitle = "" }));
        Assert.NotEqual(await Preview(new { action = "MediaNext" }), await Preview(new { action = "MediaNext", title = "", subtitle = "" }));

        Assert.False((await Tool("set_control", new { control = "keys.7", icon, icon_color = "#ff0000" })).IsError);
        Assert.Contains("#ff0000", File.ReadAllText(KeyAt(7).ImagePath));
    }

    private static KeyAssignmentModel Applied(KeyAssignmentModel key, ControlChange change)
    {
        var profile = new ProfileModel { Keys = new List<KeyAssignmentModel> { key } };
        change.Control = "keys.0";
        ProfileValidator.Apply(profile, new List<ControlChange> { change });
        return profile.Keys[0];
    }

    [Fact]
    public void EveryAction_GivesAKeySomethingToShow()
    {
        foreach (var action in Enum.GetValues<DeckActionType>().Where(a => !ActionSign.LabelsItself(a)))
        {
            var key = Applied(new KeyAssignmentModel(), new ControlChange { Action = action.ToString() });
            Assert.True(key.CustomTitle.Length > 0, $"{action} is blank");
        }
    }

    [Fact]
    public void TheSign_FillsOnlyAnEmptyKey_AndFollowsTheAction()
    {
        var key = Applied(new KeyAssignmentModel(), new ControlChange { Action = "MediaNext" });
        Assert.Equal(("▶▶", "NEXT"), (key.CustomTitle, key.CustomSubtitle));
        key = Applied(key, new ControlChange { Action = "MediaStop" });
        Assert.Equal(("■", "STOP"), (key.CustomTitle, key.CustomSubtitle));

        // an own label, a picture and a text emptied on purpose are left alone
        Assert.Equal("Mine", Applied(new KeyAssignmentModel { CustomTitle = "Mine" }, new ControlChange { Action = "MediaStop" }).CustomTitle);
        Assert.Equal("", Applied(new KeyAssignmentModel { ImagePath = "x.png" }, new ControlChange { Action = "MediaStop" }).CustomTitle);
        Assert.Equal("", Applied(new KeyAssignmentModel(), new ControlChange { Action = "MediaStop", Title = "" }).CustomSubtitle);

        // the value of a live key takes the line under its name
        key = Applied(new KeyAssignmentModel(), new ControlChange { Action = "DisplayCpuUsage" });
        Assert.Equal(("CPU %", ""), (key.CustomTitle, key.CustomSubtitle));
    }
}
