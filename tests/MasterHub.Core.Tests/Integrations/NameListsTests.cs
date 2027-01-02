using System.Reflection;
using System.Text.Json;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The names to choose from. The answers have the shape the programs document; none of them is involved.</summary>
public sealed class NameListsTests
{
    /// <summary>Answers calls by the name of the method; anything else is an error.</summary>
    public class Stub : DispatchProxy
    {
        public Dictionary<string, Func<object?[], object?>> Answers { get; } = new();
        public List<string> Calls { get; } = new();

        public static (T Service, Stub Stub) Of<T>(params (string Name, Func<object?[], object?> Answer)[] answers) where T : class
        {
            var service = Create<T, Stub>();
            var stub = (Stub)(object)service;
            foreach (var (name, answer) in answers) stub.Answers[name] = answer;
            return (service, stub);
        }

        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            lock (Calls) Calls.Add(m!.Name);
            return Answers.TryGetValue(m.Name, out var answer) ? answer(args!) : throw new NotSupportedException(m.Name);
        }
    }

    private static NameLists Lists(IHomeAssistantService? home = null, IObsService? obs = null, IStreamlabsService? streamlabs = null,
        ISpotifyService? spotify = null, IDiscordService? discord = null, IProfileService? profiles = null) =>
        new(home!, obs!, streamlabs!, spotify!, discord!, profiles ?? Stub.Of<IProfileService>(
            ("GetObsSettings", _ => new ObsSettingsModel()), ("GetStreamlabsSettings", _ => new StreamlabsSettingsModel())).Service);

    private static string Show(IReadOnlyList<NameChoice>? found) =>
        found == null ? "null" : string.Join("; ", found.Select(c => c.Detail == "" ? c.Value : $"{c.Value} = {c.Title} ({c.Detail})"));

    private static object? Reply(string request, object? data)
    {
        string about = data == null ? "" : JsonSerializer.Serialize(data);
        string? json = request switch
        {
            "GetSceneList" => """{"currentProgramSceneName":"Game","scenes":[{"sceneIndex":0,"sceneName":"Game"},{"sceneIndex":1,"sceneName":"Break"}]}""",
            "GetSceneCollectionList" => """{"currentSceneCollectionName":"Main","sceneCollections":["Main","Podcast"]}""",
            "GetProfileList" => """{"currentProfileName":"1080p","profiles":["720p","1080p"]}""",
            "GetInputList" => """{"inputs":[{"inputName":"Mic/Aux","inputKind":"wasapi_input_capture"},{"inputName":"Logo","inputKind":"image_source"}]}""",
            "GetInputMute" => about.Contains("Mic") ? """{"inputMuted":false}""" : null,   // a picture has no sound: OBS refuses
            "GetSceneItemList" => about.Contains("Game") ? """{"sceneItems":[{"sceneItemId":1,"sourceName":"Logo"},{"sceneItemId":2,"sourceName":"Webcam"}]}""" : """{"sceneItems":[{"sceneItemId":1,"sourceName":"Logo"}]}""",
            "GetGroupList" => """{"groups":["Overlay"]}""",
            "GetSourceFilterList" => about.Contains("Mic") ? """{"filters":[{"filterName":"Noise gate","filterEnabled":true}]}""" : """{"filters":[]}""",
            _ => throw new NotSupportedException(request)
        };
        return Task.FromResult<JsonElement?>(json == null ? null : JsonDocument.Parse(json).RootElement);
    }

    [Theory]
    [InlineData(NameKind.ObsScene, "Break; Game")]
    [InlineData(NameKind.ObsAudio, "Mic/Aux")]
    [InlineData(NameKind.ObsSource, "Logo = Logo (Game, Break); Webcam = Webcam (Game)")]
    [InlineData(NameKind.ObsSceneCollection, "Main; Podcast")]
    [InlineData(NameKind.ObsProfile, "1080p; 720p")]
    [InlineData(NameKind.ObsFilter, "Mic/Aux|Noise gate = Noise gate (Mic/Aux)")]
    public async Task Obs_NamesWhatTheFieldAsksFor(NameKind kind, string expected)
    {
        var (obs, _) = Stub.Of<IObsService>(("get_IsConnected", _ => true), ("SendRequestAsync", a => Reply((string)a[0]!, a[1])));
        Assert.Equal(expected, Show(await Lists(obs: obs).ReadAsync(kind)));
    }

    [Fact]
    public async Task Obs_IsConnectedFirst_AndSaysNothingWhenItDoesNotRun()
    {
        var (obs, stub) = Stub.Of<IObsService>(("get_IsConnected", _ => false), ("ConnectAsync", _ => Task.FromResult(false)));
        Assert.Null(await Lists(obs: obs).ReadAsync(NameKind.ObsScene));
        Assert.Contains("ConnectAsync", stub.Calls);
    }

    [Fact]
    public async Task HomeAssistant_LeavesOutWhatTheKeyCannotUse()
    {
        HomeAssistantEntityModel Entity(string id, string name) => new() { EntityId = id, Attributes = new() { FriendlyName = name } };
        var entities = new[] { Entity("light.desk", "Desk"), Entity("cover.blind", "Blind"), Entity("sensor.heat", "Heat"), Entity("scene.movie", "Movie"), Entity("switch.pump", "") };
        var lists = Lists(home: Stub.Of<IHomeAssistantService>(("get_IsConnected", _ => true), ("get_Entities", _ => entities)).Service);

        async Task<string> Ids(NameKind kind) => string.Join(' ', (await lists.ReadAsync(kind))!.Select(c => c.Value));
        Assert.Equal("cover.blind light.desk scene.movie switch.pump", await Ids(NameKind.HomeAssistantToggle));
        Assert.Equal("light.desk scene.movie switch.pump", await Ids(NameKind.HomeAssistantTurnOn));
        Assert.Equal("light.desk switch.pump", await Ids(NameKind.HomeAssistantTurnOff));
        Assert.Equal("cover.blind light.desk", await Ids(NameKind.HomeAssistantLevel));
        Assert.Equal("cover.blind light.desk sensor.heat scene.movie switch.pump", await Ids(NameKind.HomeAssistantEntity));
        Assert.Null(await Lists(home: Stub.Of<IHomeAssistantService>(("get_IsConnected", _ => false)).Service).ReadAsync(NameKind.HomeAssistantToggle));
    }

    [Fact]
    public async Task Streamlabs_AsksForNamesThatAReferenceDoesNotCarry()
    {
        using var streamlabs = new StreamlabsService((resource, method, _, _) => Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement<object?>((resource, method) switch
        {
            ("ScenesService", "getScenes") => new[] { new { id = "s1", name = "Gameplay" } },
            ("ScenesService", "activeScene") => new { id = "s1", name = "Gameplay" },
            ("Scene[\"s1\"]", "getItems") => new[] { new { resourceId = "Item[1]", name = "Webcam" } },
            ("AudioService", "getSources") => new[] { new { _type = "HELPER", resourceId = "Audio[mic]" } },
            ("Audio[mic]", "getModel") => new { name = "Mic/Aux" },
            _ => null
        })));
        var lists = Lists(streamlabs: streamlabs);

        Assert.Equal("Gameplay", Show(await lists.ReadAsync(NameKind.StreamlabsScene)));
        Assert.Equal("Mic/Aux", Show(await lists.ReadAsync(NameKind.StreamlabsAudio)));
        Assert.Equal("Webcam = Webcam (Gameplay)", Show(await lists.ReadAsync(NameKind.StreamlabsSource)));
    }

    [Fact]
    public async Task Spotify_KeepsTheName_UnlessTwoPlaylistsShareIt()
    {
        IReadOnlyList<SpotifyPlaylistItem> mine = [new("1", "Work", "spotify:playlist:1", null, 3), new("2", "Mix", "spotify:playlist:2", null, 3), new("3", "mix", "spotify:playlist:3", null, 3)];
        var lists = Lists(spotify: Stub.Of<ISpotifyService>(("get_IsConnected", _ => true), ("GetUserPlaylistsAsync", _ => Task.FromResult(mine))).Service);

        Assert.Equal(["spotify:playlist:2", "spotify:playlist:3", "Work"], (await lists.ReadAsync(NameKind.SpotifyPlaylist))!.Select(c => c.Value).Order());
        Assert.All((await lists.ReadAsync(NameKind.SpotifyPlaylistLink))!, c => Assert.StartsWith("spotify:playlist:", c.Value));
    }

    [Fact]
    public async Task Discord_ListsVoiceChannelsOfEveryServer()
    {
        bool refuse = false;
        using var discord = new DiscordService((opcode, json, _) =>
        {
            var root = JsonDocument.Parse(json).RootElement;
            string cmd = root.TryGetProperty("cmd", out var c) ? c.GetString()! : "";
            string data = cmd switch
            {
                "GET_GUILDS" => """{"guilds":[{"id":"10","name":"Friends"},{"id":"20","name":"Work"}]}""",
                "GET_CHANNELS" when json.Contains("\"10\"") => """{"channels":[{"id":"11","name":"general","type":0},{"id":"12","name":"General","type":2}]}""",
                "GET_CHANNELS" => """{"channels":[{"id":"21","name":"Stage","type":13}]}""",
                _ => """{"user":{"id":"1","username":"me"}}"""
            };
            string evt = refuse ? "\"ERROR\"" : cmd == "" ? "\"READY\"" : "null";
            return Task.FromResult<(DiscordIpcOpcode, string)?>((DiscordIpcOpcode.Frame, $$"""{"cmd":"{{(cmd == "" ? "DISPATCH" : cmd)}}","evt":{{evt}},"data":{{data}}}"""));
        });
        Assert.Null(await Lists(discord: discord).ReadAsync(NameKind.DiscordVoiceChannel));   // not connected

        Assert.True(await discord.ConnectAsync("123"));
        Assert.Equal("12 = General (Friends); 21 = Stage (Work)", Show(await Lists(discord: discord).ReadAsync(NameKind.DiscordVoiceChannel)));
        refuse = true;
        Assert.Null(await Lists(discord: discord).ReadAsync(NameKind.DiscordVoiceChannel));
    }

    [Fact]
    public void EveryKind_HasAProgram_AndAJobThatAsksForIt()
    {
        var asked = Enum.GetValues<DeckActionType>().Select(a => NameKinds.Of(a)).Concat(Enum.GetValues<RollerActionType>().Select(a => NameKinds.Of(a)))
            .Concat(Enum.GetValues<AudioTargetType>().Select(a => NameKinds.Of(a))).ToHashSet();
        Assert.All(Enum.GetValues<NameKind>(), kind => Assert.True(kind == NameKind.None || NameKinds.ProgramOf(kind).Length > 0));
        Assert.Equal([NameKind.HomeAssistantEntity], Enum.GetValues<NameKind>().Except(asked));   // only the live value takes any entity
    }

    [Theory]
    [InlineData("light.turn_on", "light", "turn_on", "{}")]
    [InlineData(" light.turn_on  light.desk ", "light", "turn_on", """{"entity_id":"light.desk"}""")]
    [InlineData("""light.turn_on light.desk {"brightness_pct": 40}""", "light", "turn_on", """{"brightness_pct":40,"entity_id":"light.desk"}""")]
    [InlineData("""notify.phone {"message":"Tea {hot} is ready"}""", "notify", "phone", """{"message":"Tea {hot} is ready"}""")]
    [InlineData("light.turn_off light.desk,light.sofa", "light", "turn_off", """{"entity_id":"light.desk,light.sofa"}""")]
    public void AServiceCall_CanNameItsDevice(string text, string domain, string service, string data)
    {
        var call = HomeAssistantCall.Parse(text)!;
        Assert.Equal((domain, service, data), (call.Domain, call.Service, JsonSerializer.Serialize(call.Data)));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("light")]
    [InlineData("../config.turn_on")]
    [InlineData("light.turn_on desk")]
    [InlineData("light.turn_on light.desk now")]
    [InlineData("light.turn_on {brightness}")]
    [InlineData("light.turn_on [1]")]
    public void AServiceCall_ThatMakesNoSense_IsRefused(string? text) => Assert.Null(HomeAssistantCall.Parse(text));
}
