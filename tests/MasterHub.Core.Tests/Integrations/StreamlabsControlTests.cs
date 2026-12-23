using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using MasterHub.Core.Integrations.Streamlabs;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>
/// The Streamlabs keys beyond scenes (T-34 #21), against a stand-in that answers like the documented API.
/// It is not the real program: the answers follow the API reference, a helper carries its own resourceId.
/// </summary>
public sealed class StreamlabsControlTests
{
    private sealed class Studio
    {
        public readonly List<string> Calls = new();
        public string Replay = "offline";
        public bool StudioMode;
        public bool CameraVisible = true;
        public bool MicMuted;

        public Task<JsonElement?> Answer(string resource, string method, object?[] args, CancellationToken ct)
        {
            string call = $"{resource}.{method}" + (args.Length > 0 ? $"({args[0]})" : "");
            Calls.Add(call);
            object? reply = (resource, method) switch
            {
                ("ScenesService", "getScenes") => new[] { new { id = "s1", name = "Gameplay" } },
                ("ScenesService", "activeScene") => new { _type = "HELPER", resourceId = "Scene[\"s1\"]", id = "s1", name = "Gameplay" },
                ("Scene[\"s1\"]", "getItems") => new object[]
                {
                    new { _type = "HELPER", resourceId = "Item[1]", name = "Webcam", visible = CameraVisible },
                    new { _type = "HELPER", resourceId = "Item[2]", name = "Chat", visible = true }
                },
                // the audio list without the fields: the object has to be asked
                ("AudioService", "getSources") => new[] { new { _type = "HELPER", resourceId = "Audio[mic]" } },
                ("Audio[mic]", "getModel") => new { name = "Mic/Aux", muted = MicMuted, fader = new { db = -9.5, deflection = 0.7, mul = 0.33 } },
                ("StreamingService", "getModel") => new { replayBufferStatus = Replay },
                ("TransitionsService", "getModel") => new { studioMode = StudioMode },
                _ => null
            };

            if (method == "setVisibility") CameraVisible = (bool)args[0]!;
            if (method == "setMuted") MicMuted = (bool)args[0]!;
            if (method == "startReplayBuffer") Replay = "running";
            if (method == "stopReplayBuffer") Replay = "offline";
            if (method == "enableStudioMode") StudioMode = true;
            if (method == "disableStudioMode") StudioMode = false;

            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(reply));
        }
    }

    private static async Task<(StreamlabsService, Studio)> Connected()
    {
        var studio = new Studio();
        var service = new StreamlabsService(studio.Answer);
        Assert.True(await service.EnsureConnectedAsync("127.0.0.1", 59650, null));
        return (service, studio);
    }

    [Fact]
    public async Task AFader_MovesTheMixer_AndLooksTheNameUpOnce()
    {
        var (service, studio) = await Connected();
        using var _ = service;

        Assert.True(await service.SetVolumeAsync(" mic/aux ", 50));
        Assert.True(await service.SetVolumeAsync("Mic/Aux", 100));
        Assert.False(await service.SetVolumeAsync("no such", 50));
        Assert.False(await service.SetVolumeAsync("", 50));

        Assert.Equal(new[] { $"Audio[mic].setDeflection({0.5})", "Audio[mic].setDeflection(1)" }, studio.Calls.Where(c => c.Contains("setDeflection")).ToArray());
        Assert.Equal(2, studio.Calls.Count(c => c == "AudioService.getSources"));   // the known name once, the unknown one once
    }

    [Fact]
    public async Task TheLevelOfASource_IsRead()
    {
        var (service, _) = await Connected();
        using var __ = service;

        Assert.Equal(70, await service.GetVolumeAsync(" mic/aux "));
        Assert.Null(await service.GetVolumeAsync("no such"));
        Assert.Null(await service.GetVolumeAsync(""));
    }

    [Fact]
    public async Task StreamRecordingReplayAndTransition_CallTheirMethods()
    {
        var (service, studio) = await Connected();
        using var _ = service;

        Assert.True(await service.ToggleStreamingAsync());
        Assert.True(await service.ToggleRecordingAsync());
        Assert.True(await service.SaveReplayAsync());
        Assert.True(await service.ExecuteTransitionAsync());

        Assert.Contains("StreamingService.toggleStreaming", studio.Calls);
        Assert.Contains("StreamingService.toggleRecording", studio.Calls);
        Assert.Contains("StreamingService.saveReplay", studio.Calls);
        Assert.Contains("TransitionsService.executeStudioModeTransition", studio.Calls);
    }

    [Fact]
    public async Task ReplayBufferAndStudioMode_FollowTheStateTheProgramReports()
    {
        var (service, studio) = await Connected();
        using var _ = service;

        Assert.True(await service.ToggleReplayBufferAsync());
        Assert.Equal("running", studio.Replay);
        Assert.True(await service.ToggleReplayBufferAsync());
        Assert.Equal("offline", studio.Replay);

        Assert.True(await service.ToggleStudioModeAsync());
        Assert.True(studio.StudioMode);
        Assert.True(await service.ToggleStudioModeAsync());
        Assert.False(studio.StudioMode);
    }

    [Fact]
    public async Task ASourceIsShownOrHidden_AndAnAudioSourceMuted_ByName()
    {
        var (service, studio) = await Connected();
        using var _ = service;

        Assert.True(await service.ToggleSourceAsync("webcam"));
        Assert.False(studio.CameraVisible);
        Assert.Contains("Item[1].setVisibility(False)", studio.Calls);
        Assert.DoesNotContain(studio.Calls, c => c.StartsWith("Item[2]."));

        Assert.True(await service.ToggleMuteAsync("Mic/Aux"));
        Assert.True(studio.MicMuted);
        Assert.True(await service.ToggleMuteAsync("Mic/Aux"));
        Assert.False(studio.MicMuted);

        Assert.False(await service.ToggleSourceAsync("no such source"));
        Assert.False(await service.ToggleMuteAsync(""));
    }

    [Fact]
    public async Task WithoutAToken_TheLocalPipeIsUsed_AndAnEmptyAnswerCountsAsDone()
    {
        string name = "mh-slobs-test-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var server = Task.Run(async () =>
        {
            await pipe.WaitForConnectionAsync();
            var utf8 = new UTF8Encoding(false);
            using var reader = new StreamReader(pipe, utf8, false, 1024, leaveOpen: true);
            using var writer = new StreamWriter(pipe, utf8, 1024, leaveOpen: true) { AutoFlush = true };
            while (await reader.ReadLineAsync() is { } line)
            {
                using var request = JsonDocument.Parse(line);
                int id = request.RootElement.GetProperty("id").GetInt32();
                string method = request.RootElement.GetProperty("method").GetString()!;
                // JSON-RPC of a method that returns nothing: neither result nor error
                await writer.WriteLineAsync(method == "saveReplay"
                    ? $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"error\":{{\"code\":-32600,\"message\":\"no replay\"}}}}"
                    : $"{{\"jsonrpc\":\"2.0\",\"id\":{id}}}");
            }
        });

        using (var service = new StreamlabsService(pipeName: name))
        {
            Assert.True(await service.EnsureConnectedAsync("127.0.0.1", 1, null));
            Assert.True(await service.ToggleStreamingAsync());
            Assert.False(await service.SaveReplayAsync());
        }

        pipe.Dispose();
        try { await server.WaitAsync(TimeSpan.FromSeconds(5)); } catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
    }
}
