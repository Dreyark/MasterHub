using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Profiles;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using SIPSorcery.Net;
using static MasterHub.Core.Tests.Integrations.ClientTesting;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>The JetKVM client against a device of our own: sign-in over HTTP, commands over a real WebRTC channel that stays on this computer.</summary>
public sealed class JetKvmClientTests : IAsyncLifetime
{
    private readonly ConcurrentQueue<JsonElement> _commands = new();
    private readonly string _pins = Path.Combine(Path.GetTempPath(), "mh-pins-" + Guid.NewGuid().ToString("N") + ".json");
    private MockServer _device = null!;
    private JetKvmService _jetKvm = null!;
    private RTCPeerConnection? _peer;
    private int _logins;
    private bool _oldFirmware;   // no web socket for the signaling, only POST /webrtc/session
    private bool _noRemoteControl;

    public async Task InitializeAsync()
    {
        _device = await MockServer.StartAsync(app =>
        {
            app.MapGet("/device/status", () => Results.Text("""{"isSetup":true}""", "application/json"));
            app.MapGet("/device", (HttpContext c) => SignedIn(c) ? Results.Text("""{"deviceId":"kvm-1","authMode":"password"}""", "application/json") : Results.Unauthorized());
            app.MapPost("/auth/login-local", async (HttpContext c) =>
            {
                _logins++;
                var body = await JsonDocument.ParseAsync(c.Request.Body);
                if (body.RootElement.GetProperty("password").GetString() != "secret") return Results.Unauthorized();
                c.Response.Headers.Append("Set-Cookie", "authToken=t0k; Path=/; HttpOnly");
                return Results.Ok();
            });
            app.MapGet("/webrtc/signaling/client", async (HttpContext c) =>
            {
                if (_oldFirmware || _noRemoteControl || !c.WebSockets.IsWebSocketRequest || !SignedIn(c)) { c.Response.StatusCode = 404; return; }
                using var socket = await c.WebSockets.AcceptWebSocketAsync();
                try
                {
                    while (await ReceiveTextAsync(socket) is { } text)
                    {
                        var message = JsonDocument.Parse(text).RootElement;
                        if (message.GetProperty("type").GetString() != "offer") continue;
                        string answer = await AnswerAsync(message.GetProperty("data").GetProperty("sd").GetString()!);
                        await MockServer.SendJsonAsync(socket, new { type = "answer", data = answer });
                    }
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException) { }
            });
            app.MapPost("/webrtc/session", async (HttpContext c) =>
            {
                if (!_oldFirmware || !SignedIn(c)) return Results.NotFound();
                var body = await JsonDocument.ParseAsync(c.Request.Body);
                return Results.Json(new { sd = await AnswerAsync(body.RootElement.GetProperty("sd").GetString()!) });
            });
        });
        _jetKvm = new JetKvmService(new CertificatePins(_pins)) { RtcBindAddress = IPAddress.Loopback };
        Configure("secret");
    }

    public async Task DisposeAsync()
    {
        _jetKvm.Dispose();
        _peer?.close();
        await _device.DisposeAsync();
        File.Delete(_pins);
    }

    private void Configure(string password) =>
        _jetKvm.Configure(new JetKvmSettingsModel { Host = MockServer.Host, Port = _device.Port, LocalPassword = password, AutoConnect = false });

    private static bool SignedIn(HttpContext c) => c.Request.Headers.Cookie.ToString().Contains("authToken=t0k");

    private async Task<string> AnswerAsync(string offer)
    {
        string sdp = JsonDocument.Parse(Convert.FromBase64String(offer)).RootElement.GetProperty("sdp").GetString()!;
        _peer = new RTCPeerConnection(new RTCConfiguration { X_BindAddress = IPAddress.Loopback });
        _peer.ondatachannel += channel => channel.onmessage += (_, _, data) =>
        {
            var request = JsonDocument.Parse(data).RootElement.Clone();
            _commands.Enqueue(request);
            int id = request.GetProperty("id").GetInt32();
            channel.send(request.GetProperty("method").GetString() == "getATXState"
                ? $$$"""{"jsonrpc":"2.0","id":{{{id}}},"result":{"power":true,"hdd":false}}"""
                : request.GetProperty("params").GetProperty("action").GetString() == "reset"
                    ? $$$"""{"jsonrpc":"2.0","id":{{{id}}},"error":{"code":-32603,"message":"no ATX board"}}"""
                    : $$$"""{"jsonrpc":"2.0","id":{{{id}}},"result":true}""");
        };
        Assert.Equal(SetDescriptionResultEnum.OK, _peer.setRemoteDescription(new RTCSessionDescriptionInit { type = RTCSdpType.offer, sdp = sdp }));
        var answer = _peer.createAnswer(null);
        await _peer.setLocalDescription(answer);
        string json = JsonSerializer.Serialize(new { type = "answer", sdp = _peer.localDescription.sdp.ToString() });
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDevice_IsSignedInto_AndTellsWhetherThePcIsOn(bool oldFirmware)
    {
        _oldFirmware = oldFirmware;
        var (ok, message) = await _jetKvm.TestConnectionDetailedAsync();

        Assert.True(ok, message);
        Assert.Equal("kvm-1", _jetKvm.DeviceId);
        Assert.True(_jetKvm.IsConnected);
        Assert.True(_jetKvm.LastPowerState, message);
        Assert.False(_jetKvm.LastHddState);
        Assert.Equal(1, _logins);
    }

    [Fact]
    public async Task ThePowerButton_SendsItsCommand_AndARefusalIsNotASuccess()
    {
        Assert.True(await _jetKvm.PowerShortPressAsync());
        Assert.True(await _jetKvm.PowerLongPressAsync());
        Assert.False(await _jetKvm.ResetAsync());

        Assert.Equal(new[] { "power-short", "power-long", "reset" },
            _commands.Where(c => c.GetProperty("method").GetString() == "setATXPowerAction").Select(c => c.GetProperty("params").GetProperty("action").GetString()));
    }

    [Fact]
    public async Task AWrongPassword_IsNotAConnection()
    {
        Configure("wrong");
        var (ok, _) = await _jetKvm.TestConnectionDetailedAsync();

        Assert.False(ok);
        Assert.False(_jetKvm.IsConnected || _jetKvm.IsAuthenticated);
        Assert.False(await _jetKvm.PowerShortPressAsync());
        Assert.Empty(_commands);
    }

    [Fact]
    public async Task WithoutTheCommandChannel_TheDeviceIsFound_ButNoButtonClaimsToWork()
    {
        _noRemoteControl = true;
        Assert.True(await _jetKvm.TestConnectionAsync());
        Assert.False(await _jetKvm.PowerShortPressAsync());
    }
}
