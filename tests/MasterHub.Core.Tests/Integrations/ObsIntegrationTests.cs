using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MasterHub.Core.Integrations.Obs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>Prawdziwy klient ObsService rozmawiający z atrapą serwera obs-websocket v5.</summary>
public class ObsIntegrationTests
{
    internal static async Task<bool> WaitFor(Func<bool> condition, int timeoutMs = 4000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }

    private static string SpecAuth(string password, string salt, string challenge)
    {
        // obs-websocket 5.x: Base64(SHA256(Base64(SHA256(password + salt)) + challenge))
        string secret = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + salt)));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret + challenge)));
    }

    private sealed class ObsMock
    {
        public string Password = "secret";
        public JsonElement? Identify;
        public readonly List<string> RequestTypes = new();
        public readonly List<(string Type, string Data)> Sent = new();
        public WebSocket? Socket;
    }

    private static Task<MockServer> Start(ObsMock mock) => MockServer.StartAsync(app =>
    {
        app.Map("/", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            mock.Socket = ws;
            await MockServer.SendJsonAsync(ws, new
            {
                op = 0,
                d = new { obsWebSocketVersion = "5.5.0", rpcVersion = 1, authentication = new { challenge = "chal-123", salt = "salt-456" } }
            });

            var identify = await MockServer.ReceiveJsonAsync(ws);
            mock.Identify = identify;
            string? sent = identify?.GetProperty("d").TryGetProperty("authentication", out var a) == true ? a.GetString() : null;
            if (sent != SpecAuth(mock.Password, "salt-456", "chal-123"))
            {
                await ws.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", CancellationToken.None);
                return;
            }
            await MockServer.SendJsonAsync(ws, new { op = 2, d = new { negotiatedRpcVersion = 1 } });

            while (ws.State == WebSocketState.Open)
            {
                JsonElement? msg;
                try { msg = await MockServer.ReceiveJsonAsync(ws, 30000); } catch { break; }
                if (msg == null) break;
                if (msg.Value.GetProperty("op").GetInt32() != 6) continue;
                var d = msg.Value.GetProperty("d");
                string type = d.GetProperty("requestType").GetString()!;
                string id = d.GetProperty("requestId").GetString()!;
                lock (mock.RequestTypes) mock.RequestTypes.Add(type);
                string requestData = d.TryGetProperty("requestData", out var rd) ? rd.GetRawText() : "";
                lock (mock.Sent) mock.Sent.Add((type, requestData));
                bool ok = !requestData.Contains("nope");

                object data = type switch
                {
                    "GetStreamStatus" => new { outputActive = false },
                    "ToggleStream" => new { outputActive = true },
                    "GetCurrentProgramScene" => new { currentProgramSceneName = "Gameplay" },
                    "GetRecordStatus" => new { outputActive = false },
                    "GetStudioModeEnabled" => new { studioModeEnabled = false },
                    "GetSceneItemId" => new { sceneItemId = 7 },
                    "GetSceneItemEnabled" => new { sceneItemEnabled = true },
                    "GetInputVolume" => new { inputVolumeMul = requestData.Contains("Loud") ? 2.0 : 0.125, inputVolumeDb = -18.06 },
                    "GetSourceFilter" => new { filterEnabled = false },
                    "GetInputMute" => new { inputMuted = true },
                    _ => new { }
                };
                await MockServer.SendJsonAsync(ws, new
                {
                    op = 7,
                    d = new { requestType = type, requestId = id, requestStatus = new { result = ok, code = ok ? 100 : 600 }, responseData = data }
                });
            }
        });
    });

    [Fact]
    public async Task Connect_WithPassword_UsesSpecAuth_RunsRequests_AndTracksEvents()
    {
        var mock = new ObsMock();
        await using var server = await Start(mock);
        using var obs = new ObsService();

        bool connected = await obs.ConnectAsync(MockServer.Host, server.Port, "secret");

        Assert.True(connected, obs.LastError);
        Assert.Equal("5.5.0", obs.ObsWebSocketVersion);
        var identifyD = mock.Identify!.Value.GetProperty("d");
        Assert.Equal(1, identifyD.GetProperty("rpcVersion").GetInt32());
        Assert.Equal(2047, identifyD.GetProperty("eventSubscriptions").GetInt32());

        // stan początkowy pobierany asynchronicznie po połączeniu
        Assert.True(await WaitFor(() => obs.CurrentProgramSceneName == "Gameplay"));

        Assert.True(await obs.ToggleStreamAsync());
        Assert.True(obs.IsStreaming);
        Assert.Contains("ToggleStream", mock.RequestTypes);

        // zdarzenie serwera przestawia stan klienta
        await MockServer.SendJsonAsync(mock.Socket!, new
        {
            op = 5,
            d = new { eventType = "StreamStateChanged", eventIntent = 64, eventData = new { outputActive = false, outputState = "OBS_WEBSOCKET_OUTPUT_STOPPED" } }
        });
        Assert.True(await WaitFor(() => !obs.IsStreaming));

        await MockServer.SendJsonAsync(mock.Socket!, new
        {
            op = 5,
            d = new { eventType = "CurrentProgramSceneChanged", eventIntent = 4, eventData = new { sceneName = "Starting Soon" } }
        });
        Assert.True(await WaitFor(() => obs.CurrentProgramSceneName == "Starting Soon"));
    }

    [Fact]
    public async Task ExtraCommands_SendWhatObsExpects_AndSayWhenTheyFail()
    {
        var mock = new ObsMock();
        await using var server = await Start(mock);
        using var obs = new ObsService();
        Assert.True(await obs.ConnectAsync(MockServer.Host, server.Port, "secret"), obs.LastError);

        Assert.True(await obs.ToggleSourceVisibilityAsync("Webcam"));
        Assert.True(await obs.ToggleFilterAsync("Webcam | Blur"));
        Assert.True(await obs.ToggleRecordPauseAsync());
        Assert.True(await obs.SetSceneCollectionAsync("Streaming"));
        Assert.True(await obs.SetSourceVolumeAsync("Mic/Aux", 50));
        Assert.False(await obs.SetSourceVolumeAsync("", 50));
        Assert.Equal(50, await obs.GetSourceVolumeAsync("Mic/Aux"));      // the same way as when it is set
        Assert.True(await obs.GetSourceVolumeAsync("Loud") > 100);        // above 0 dB
        Assert.Null(await obs.GetSourceVolumeAsync("nope"));
        Assert.Null(await obs.GetSourceVolumeAsync(""));
        Assert.False(await obs.ToggleSourceMuteAsync("nope"));
        Assert.False(await obs.ToggleSourceMuteAsync(""));
        Assert.False(await obs.ToggleFilterAsync("no separator"));

        string Data(string type) => mock.Sent.Last(s => s.Type == type).Data;
        Assert.Contains("\"sceneItemEnabled\":false", Data("SetSceneItemEnabled"));
        Assert.Contains("\"sceneItemId\":7", Data("SetSceneItemEnabled"));
        Assert.Contains("\"filterEnabled\":true", Data("SetSourceFilterEnabled"));
        Assert.Contains("\"filterName\":\"Blur\"", Data("SetSourceFilterEnabled"));
        Assert.Contains("\"sceneCollectionName\":\"Streaming\"", Data("SetCurrentSceneCollection"));

        Assert.Contains("\"inputName\":\"Mic/Aux\"", Data("SetInputVolume"));
        Assert.Contains("\"inputVolumeMul\":0.125", Data("SetInputVolume"));

        string folder = Path.Combine(Path.GetTempPath(), "mh_obs_" + Guid.NewGuid().ToString("N"));
        Assert.True(await obs.SaveScreenshotAsync(folder, new DateTime(2026, 1, 2, 3, 4, 5)));
        Assert.Contains("obs-2026-01-02_03-04-05-000.png", Data("SaveSourceScreenshot"));
        Assert.Contains("\"sourceName\":\"Gameplay\"", Data("SaveSourceScreenshot"));
        Directory.Delete(folder);
    }

    [Fact]
    public async Task APausedRecording_IsStillARecording_AndSourcesCanBeAskedFor()
    {
        var mock = new ObsMock();
        await using var server = await Start(mock);
        using var obs = new ObsService();
        Assert.True(await obs.ConnectAsync(MockServer.Host, server.Port, "secret"), obs.LastError);
        Assert.True(await WaitFor(() => { lock (mock.RequestTypes) return mock.RequestTypes.Contains("GetStudioModeEnabled"); }));   // the questions after connecting are over
        await obs.RefreshRecordStatusAsync();

        // obs-websocket reports outputActive = false for a pause (EventHandler_Outputs.cpp)
        Task Tell(bool active, string state) => MockServer.SendJsonAsync(mock.Socket!, new
        {
            op = 5,
            d = new { eventType = "RecordStateChanged", eventIntent = 64, eventData = new { outputActive = active, outputState = "OBS_WEBSOCKET_OUTPUT_" + state } }
        });
        await Tell(true, "STARTED");
        Assert.True(await WaitFor(() => obs.IsRecording && !obs.IsRecordPaused));
        await Tell(false, "PAUSED");
        Assert.True(await WaitFor(() => obs.IsRecordPaused));
        Assert.True(obs.IsRecording);
        await Tell(true, "RESUMED");
        Assert.True(await WaitFor(() => !obs.IsRecordPaused));
        await Tell(false, "STOPPED");
        Assert.True(await WaitFor(() => !obs.IsRecording));

        Assert.True(await obs.GetSourceMutedAsync("Mic"));
        Assert.True(await obs.GetSourceVisibleAsync("Camera"));
        Assert.False(await obs.GetFilterEnabledAsync("Camera|Blur"));
        Assert.Null(await obs.GetSourceMutedAsync("nope"));
        Assert.Null(await obs.GetSourceVisibleAsync("nope"));
        Assert.Null(await obs.GetFilterEnabledAsync("Camera"));
    }

    [Fact]
    public async Task Connect_WithWrongPassword_Fails_AndExplainsWhy()
    {
        var mock = new ObsMock { Password = "right-password" };
        await using var server = await Start(mock);
        using var obs = new ObsService();

        bool connected = await obs.ConnectAsync(MockServer.Host, server.Port, "wrong-password");

        Assert.False(connected);
        Assert.False(obs.IsConnected);
        Assert.Contains("4009", obs.LastError ?? "");
    }

    [Fact]
    public async Task Connect_ServerRequiresPassword_ButNoneConfigured_FailsWithMessage()
    {
        var mock = new ObsMock();
        await using var server = await Start(mock);
        using var obs = new ObsService();

        bool connected = await obs.ConnectAsync(MockServer.Host, server.Port, "");

        Assert.False(connected);
        Assert.Contains("hasła", obs.LastError ?? "");
    }

    [Fact]
    public async Task Requests_WhenDisconnected_ReturnFalseWithoutThrowing()
    {
        using var obs = new ObsService();
        Assert.False(await obs.ToggleStreamAsync());
        Assert.False(await obs.StartRecordAsync());
    }
}
