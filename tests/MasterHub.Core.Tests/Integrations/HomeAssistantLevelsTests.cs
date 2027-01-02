using System.Reflection;
using System.Text.Json;
using MasterHub.Core.Integrations.HomeAssistant;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>Levels of Home Assistant devices. The states have the shape Home Assistant documents; no server is involved.</summary>
public class HomeAssistantLevelsTests
{
    public class FakeHome : DispatchProxy
    {
        public bool Connected = true, Works = true;
        public List<HomeAssistantEntityModel> Devices { get; } = new();
        public List<string> Calls { get; } = new();

        public static (IHomeAssistantService Service, FakeHome Home) With(params string[] states)
        {
            var service = Create<IHomeAssistantService, FakeHome>();
            var home = (FakeHome)(object)service;
            home.Devices.AddRange(states.Select(s => JsonSerializer.Deserialize<HomeAssistantEntityModel>(s)!));
            return (service, home);
        }

        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            switch (m!.Name)
            {
                case "get_IsConnected": return Connected;
                case "get_Entities": return Devices;
                case "GetEntityStateAsync": return Task.FromResult(Devices.FirstOrDefault(d => d.EntityId == (string)args![0]!));
                case "TurnOffAsync": Calls.Add($"off {args![0]}"); return Task.FromResult(Works);
                case "SetLightBrightnessAsync": Calls.Add($"light {args![0]} {args[1]}"); return Task.FromResult(Works);
                case "CallServiceAsync": Calls.Add($"{args![0]}.{args[1]} {JsonSerializer.Serialize(args[3])}"); return Task.FromResult(Works);
                default: throw new NotSupportedException(m.Name);
            }
        }
    }

    private const string Light = """{"entity_id":"light.desk","state":"on","attributes":{"brightness":100}}""";
    private const string Tv = """{"entity_id":"media_player.tv","state":"playing","attributes":{"volume_level":0.3,"is_volume_muted":false}}""";
    private const string Blind = """{"entity_id":"cover.blind","state":"open","attributes":{"current_position":40}}""";
    private const string Fan = """{"entity_id":"fan.room","state":"on","attributes":{"percentage":33,"percentage_step":33.3333}}""";
    private const string Heating = """{"entity_id":"climate.room","state":"heat","attributes":{"temperature":21,"current_temperature":19.4,"min_temp":7,"max_temp":35,"target_temp_step":0.5}}""";
    private const string Number = """{"entity_id":"number.speed","state":"200","attributes":{"min":0,"max":1000,"step":1}}""";
    private const string Few = """{"entity_id":"input_number.level","state":"3.0","attributes":{"min":0,"max":10,"step":1}}""";

    [Theory]
    [InlineData(Light, 50, "light light.desk 128", 50)]
    [InlineData(Light, 0, "off light.desk", 0)]
    [InlineData(Tv, 45, """media_player.volume_set {"entity_id":"media_player.tv","volume_level":0.45}""", 45)]
    [InlineData(Blind, 100, """cover.set_cover_position {"entity_id":"cover.blind","position":100}""", 100)]
    [InlineData(Fan, 60, """fan.set_percentage {"entity_id":"fan.room","percentage":60}""", 60)]
    [InlineData(Heating, 50, """climate.set_temperature {"entity_id":"climate.room","temperature":21}""", 50)]
    [InlineData(Heating, 52, """climate.set_temperature {"entity_id":"climate.room","temperature":21.5}""", 52)]
    [InlineData(Few, 44, """input_number.set_value {"entity_id":"input_number.level","value":4}""", 40)]
    public async Task AFader_CoversTheWholeRange(string state, int percent, string call, int reached)
    {
        var (service, home) = FakeHome.With(state);
        var level = await new HomeAssistantLevels(service).SetAsync(home.Devices[0].EntityId, percent);
        Assert.Equal(call, Assert.Single(home.Calls));
        Assert.Equal(reached, level!.Value.Percent);
    }

    [Theory]
    [InlineData(Light, 1, "light light.desk 115")]
    [InlineData(Light, -7, "off light.desk")]
    [InlineData(Tv, 2, """media_player.volume_set {"entity_id":"media_player.tv","volume_level":0.34}""")]
    [InlineData(Tv, -100, """media_player.volume_set {"entity_id":"media_player.tv","volume_level":0}""")]
    [InlineData(Blind, -1, """cover.set_cover_position {"entity_id":"cover.blind","position":35}""")]
    [InlineData(Fan, 1, """fan.set_percentage {"entity_id":"fan.room","percentage":66}""")]
    [InlineData(Heating, 1, """climate.set_temperature {"entity_id":"climate.room","temperature":21.5}""")]
    [InlineData(Number, 1, """number.set_value {"entity_id":"number.speed","value":220}""")]
    [InlineData(Few, 1, """input_number.set_value {"entity_id":"input_number.level","value":4}""")]
    public async Task AKnob_StepsFromWhereTheDeviceStands(string state, int detents, string call)
    {
        var (service, home) = FakeHome.With(state);
        Assert.NotNull(await new HomeAssistantLevels(service).StepAsync(home.Devices[0].EntityId, detents));
        Assert.Equal(call, Assert.Single(home.Calls));
    }

    [Fact]
    public async Task ADeviceThatIsStillMoving_IsSteppedFromWhereItWasSent()
    {
        var (service, home) = FakeHome.With(Blind);
        var now = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var levels = new HomeAssistantLevels(service, () => now);

        await levels.StepAsync("cover.blind", 2);
        await levels.StepAsync("cover.blind", 2);   // it still says 40
        Assert.Contains("\"position\":60", home.Calls[1]);

        now += TimeSpan.FromMinutes(1);
        await levels.StepAsync("cover.blind", 1);   // somebody moved it back meanwhile
        Assert.Contains("\"position\":45", home.Calls[2]);
    }

    [Fact]
    public async Task AtTheEndOfTheRange_NothingIsSent()
    {
        var (service, home) = FakeHome.With("""{"entity_id":"cover.blind","state":"open","attributes":{"current_position":100}}""");
        Assert.Equal(100, (await new HomeAssistantLevels(service).StepAsync("cover.blind", 3))!.Value.Percent);
        Assert.Empty(home.Calls);
    }

    [Fact]
    public async Task ALightThatIsOff_StartsAtTheBottom()
    {
        var (service, home) = FakeHome.With("""{"entity_id":"light.desk","state":"off","attributes":{"brightness":200}}""");
        await new HomeAssistantLevels(service).StepAsync("light.desk", 1);
        Assert.Equal("light light.desk 15", Assert.Single(home.Calls));
    }

    [Theory]
    [InlineData("""{"entity_id":"media_player.tv","state":"off","attributes":{}}""")]           // says no volume while it is off
    [InlineData("""{"entity_id":"cover.blind","state":"unavailable","attributes":{"current_position":4}}""")]
    [InlineData("""{"entity_id":"climate.room","state":"off","attributes":{"temperature":null,"min_temp":7,"max_temp":35}}""")]
    [InlineData("""{"entity_id":"number.speed","state":"5","attributes":{}}""")]
    [InlineData("""{"entity_id":"switch.pump","state":"on","attributes":{}}""")]
    public async Task WithoutALevel_NothingIsGuessed(string state)
    {
        var (service, home) = FakeHome.With(state);
        Assert.Null(await new HomeAssistantLevels(service).StepAsync(home.Devices[0].EntityId, 1));
        Assert.Empty(home.Calls);
    }

    [Fact]
    public async Task ARefusal_OrNoConnection_IsNoLevel()
    {
        var (service, home) = FakeHome.With(Light, Blind);
        var levels = new HomeAssistantLevels(service);
        home.Works = false;
        Assert.Null(await levels.StepAsync("cover.blind", 2));
        home.Works = true;
        await levels.StepAsync("cover.blind", 1);
        Assert.Contains("\"position\":45", home.Calls[^1]);   // the refused step is not remembered
        home.Connected = false;
        Assert.Null(await levels.SetAsync("light.desk", 10));
    }

    [Theory]
    [InlineData("light.desk", true)]
    [InlineData(" Cover.Blind ", true)]
    [InlineData("switch.desk", false)]
    [InlineData("light.", false)]
    [InlineData("light", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Supports_LooksAtTheKind(string? id, bool yes) => Assert.Equal(yes, HomeAssistantLevels.Supports(id));

    [Fact]
    public void WithoutAName_TheFirstLightById_IsMeant()
    {
        var (service, _) = FakeHome.With(Tv, """{"entity_id":"light.sofa"}""", """{"entity_id":"light.desk"}""");
        Assert.Equal("light.desk", new HomeAssistantLevels(service).FirstLight());
        Assert.Equal("", HomeAssistantLevels.EntityOf("MasterVolume, ScrollVertical"));
    }
}
