using System.Reflection;
using System.Text.Json;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Localization;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>What a live value reads from OBS. The answers have the shape of the obs-websocket 5 documentation; no OBS is involved.</summary>
public class ObsStatTests
{
    /// <summary>An OBS that answers requests with the given JSON.</summary>
    public class FakeObs : DispatchProxy
    {
        public bool Connected = true;
        public Dictionary<string, string> Answers { get; } = new();

        public static (IObsService Service, FakeObs Obs) Start()
        {
            var service = Create<IObsService, FakeObs>();
            return (service, (FakeObs)(object)service);
        }

        protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
        {
            "get_IsConnected" => Connected,
            "SendRequestAsync" => Task.FromResult(Answers.TryGetValue((string)args![0]!, out var json) ? JsonDocument.Parse(json).RootElement : (JsonElement?)null),
            _ => throw new NotSupportedException(m.Name)
        };
    }

    private static string Stream(double bytes, double ms, int lost = 0, int total = 0) =>
        $$"""{"outputActive":true,"outputBytes":{{bytes}},"outputDuration":{{ms}},"outputSkippedFrames":{{lost}},"outputTotalFrames":{{total}}}""";

    [Theory]
    [InlineData(ObsStat.DroppedFrames, "1.2%", 1.2)]
    [InlineData(ObsStat.StreamTime, "1:02:05", 62.083)]
    [InlineData(ObsStat.RecordTime, "4:09", 4.15)]
    [InlineData(ObsStat.Fps, "60 FPS", 59.94)]
    [InlineData(ObsStat.Cpu, "3.5%", 3.52)]
    [InlineData(ObsStat.FreeSpace, "200 GB", 200)]
    public async Task EachValue_ComesWithItsUnit(ObsStat stat, string text, double number)
    {
        var (service, obs) = FakeObs.Start();
        obs.Answers["GetStreamStatus"] = Stream(1000, 3725000, lost: 120, total: 10000);
        obs.Answers["GetRecordStatus"] = """{"outputActive":true,"outputPaused":false,"outputDuration":249000}""";
        obs.Answers["GetStats"] = """{"cpuUsage":3.52,"activeFps":59.94,"availableDiskSpace":204800.0}""";

        var reading = await new ObsStatReader(service).ReadAsync(stat);

        Assert.Equal((LiveReadingState.Ok, text), (reading!.State, reading.Raw));
        Assert.Equal(number, reading.Numeric!.Value, 2);
    }

    [Fact]
    public async Task TheBitrate_IsWhatWasSentSinceTheLastLook()
    {
        var (service, obs) = FakeObs.Start();
        var reader = new ObsStatReader(service);
        async Task<string?> Read(double bytes, double ms) { obs.Answers["GetStreamStatus"] = Stream(bytes, ms); return (await reader.ReadAsync(ObsStat.Bitrate))!.Raw; }

        Assert.Equal("4000 kb/s", await Read(5_000_000, 10_000));    // the first look: the average so far
        Assert.Equal("6000 kb/s", await Read(8_750_000, 15_000));
        Assert.Equal("6000 kb/s", await Read(8_750_000, 15_400));    // a press right after it says nothing new
        Assert.Equal("0 kb/s", await Read(8_750_000, 20_000));
        Assert.Equal("2000 kb/s", await Read(500_000, 2_000));       // another stream
    }

    [Fact]
    public async Task WithoutAStream_NoLimitIsReached_AndWithoutObsThereIsNoValue()
    {
        var (service, obs) = FakeObs.Start();
        obs.Answers["GetStreamStatus"] = """{"outputActive":false,"outputBytes":0,"outputDuration":0,"outputSkippedFrames":0,"outputTotalFrames":0}""";
        var clock = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        using var live = new LiveValueService(now: () => clock, obs: new ObsStatReader(service).ReadAsync);
        var lost = new LiveValueSettings { Kind = LiveValueSourceKind.Obs, ObsStat = ObsStat.DroppedFrames, RefreshSeconds = 5, WarnAt = 1, AlertAt = 5 };
        var space = new LiveValueSettings { Kind = LiveValueSourceKind.Obs, ObsStat = ObsStat.FreeSpace, RefreshSeconds = 5, WarnAt = 20, AlertAt = 5, Worse = WorseWhen.Lower };
        Assert.True(lost.IsConfigured);
        Assert.NotEqual(lost.SourceId(), space.SourceId());
        live.SetDemand([lost, space]);

        await live.TickAsync();
        var shown = LiveValueFormatter.Render(live.GetReading(lost), lost);
        Assert.Equal(("– " + LocalizationService.Instance.GetString("Live_Offline", ""), LiveSeverity.Normal), (shown.Text, shown.Severity));
        Assert.Equal(LiveReadingState.Error, live.GetReading(space).State);   // OBS did not answer

        obs.Answers["GetStreamStatus"] = Stream(1, 60_000, lost: 6, total: 100);
        obs.Answers["GetStats"] = """{"availableDiskSpace":10240}""";
        clock += TimeSpan.FromSeconds(6);
        await live.TickAsync();
        shown = LiveValueFormatter.Render(live.GetReading(lost), lost);
        Assert.Equal(("6%", LiveSeverity.Alert), (shown.Text, shown.Severity));
        shown = LiveValueFormatter.Render(live.GetReading(space), space);
        Assert.Equal(("10 GB", LiveSeverity.Warning), (shown.Text, shown.Severity));

        obs.Connected = false;
        clock += TimeSpan.FromSeconds(6);
        await live.TickAsync();
        Assert.Equal(LiveReadingState.Error, live.GetReading(lost).State);
    }

    [Theory]
    [InlineData(ObsStat.DroppedFrames, "GetStreamStatus")]
    [InlineData(ObsStat.Cpu, "GetStats")]
    public async Task AnAnswerWithoutTheNumber_IsNoValue(ObsStat stat, string request)
    {
        var (service, obs) = FakeObs.Start();
        obs.Answers[request] = """{"outputActive":true,"cpuUsage":null}""";
        Assert.Null(await new ObsStatReader(service).ReadAsync(stat));
    }
}
