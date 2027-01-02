using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Security;

namespace MasterHub.Core.Api.Client;

/// <summary>MasterHub is not running (or not reachable): the CLI says so plainly and exits with 1.</summary>
public sealed class MasterHubNotRunningException : Exception
{
    public MasterHubNotRunningException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>The app answered, but not with success. <see cref="Exception.Message"/> already carries the reason the app gave.</summary>
public sealed class ApiException : Exception
{
    public ApiException(int status, string message, IReadOnlyList<string>? errors = null, IReadOnlyList<string>? warnings = null) : base(message)
    {
        Status = status;
        Errors = errors ?? Array.Empty<string>();
        Warnings = warnings ?? Array.Empty<string>();
    }

    /// <summary>HTTP status (0 = no answer in time).</summary>
    public int Status { get; }

    /// <summary>Everything the validator found wrong (422): the request was refused as a whole.</summary>
    public IReadOnlyList<string> Errors { get; }

    public IReadOnlyList<string> Warnings { get; }
}

/// <summary>Where the running app listens and the token it wants (<c>api-port</c> and <c>api-token</c> in its data folder).</summary>
public sealed record ApiConnection(int Port, string Token)
{
    /// <summary>The data folder the app writes its port and token to.</summary>
    public static string DefaultDirectory => AppFolder.Path;

    /// <summary>
    /// Reads the connection fresh (never cached: the app picks a new token at every start). Throws <see cref="MasterHubNotRunningException"/>
    /// when the files are missing or unreadable, which is what a closed app looks like.
    /// </summary>
    public static ApiConnection Read(string? directory = null, ISecretProtectionService? secrets = null)
    {
        directory ??= DefaultDirectory;
        string portFile = Path.Combine(directory, "api-port");
        string tokenFile = Path.Combine(directory, "api-token");

        if (!File.Exists(portFile) || !File.Exists(tokenFile))
            throw new MasterHubNotRunningException($"MasterHub is not running (no api-port / api-token in {directory}). Start the app first.");

        try
        {
            if (!int.TryParse(File.ReadAllText(portFile).Trim(), out int port) || port is < 1 or > 65535)
                throw new MasterHubNotRunningException("MasterHub is not running (the api-port file is not a port number).");

            string token = (secrets ?? new SecretProtectionService()).Unprotect(File.ReadAllText(tokenFile).Trim()) ?? "";
            if (token.Length == 0)
                throw new MasterHubNotRunningException("MasterHub is not running (the api-token file cannot be read by this Windows user).");

            return new ApiConnection(port, token);
        }
        catch (IOException ex)
        {
            throw new MasterHubNotRunningException("MasterHub is not running (its api files are being written or removed).", ex);
        }
    }
}

/// <summary>What a client of the local API can do (T-24). The CLI, and later the MCP server, use only this.</summary>
public interface ILocalApiClient : IDisposable
{
    /// <summary>The connection it talks over (the port shows in <c>doctor</c>).</summary>
    ApiConnection Connection { get; }

    Task<ApiVersion> GetVersionAsync(CancellationToken ct = default);
    Task<ApiState> GetStateAsync(CancellationToken ct = default);
    Task<ApiModules> GetModulesAsync(CancellationToken ct = default);
    Task ActivateProfileAsync(string profileId, CancellationToken ct = default);
    Task<CreatedProfile> CreateProfileAsync(string name, CancellationToken ct = default);
    Task<PageResult> AddPageAsync(string profileId, string? name, CancellationToken ct = default);
    Task<PageResult> DeletePageAsync(string profileId, int page, CancellationToken ct = default);
    Task<ApiApps> GetAppsAsync(CancellationToken ct = default);
    Task<ControlsResult> SetControlsAsync(string profileId, IReadOnlyList<ControlChange> changes, CancellationToken ct = default);
    Task SetLightsAsync(string mode, string? color, CancellationToken ct = default);

    /// <summary>Sets, changes or takes off the living deck of a profile or one of its pages (T-23).</summary>
    Task<SceneResult> SetSceneAsync(string profileId, SceneRequest scene, CancellationToken ct = default);

    /// <summary>Draws a key the way the deck would show it, without saving anything (T-04 <c>/api/preview</c>).</summary>
    Task<KeyPreviewResult> PreviewKeyAsync(ControlChange change, CancellationToken ct = default);

    /// <summary>Tells the app what a Claude Code hook reported (T-25). Only the fields of <see cref="MasterHub.Core.Status.AgentRequest"/> exist.</summary>
    /// <summary>What an app or a script reports (<c>POST /api/state</c>).</summary>
    Task PostStateAsync(MasterHub.Core.Status.StateRequest request, CancellationToken ct = default);

    Task PostAgentAsync(MasterHub.Core.Status.AgentRequest request, CancellationToken ct = default);

    /// <summary>Hands over a picture or an animation; the answer is the id a key refers to.</summary>
    Task<ImageResult> AddImageAsync(ImageRequest request, CancellationToken ct = default);

    /// <summary>One profile as the app exports it (credentials removed), as raw JSON.</summary>
    Task<JsonElement> GetProfileAsync(string profileId, CancellationToken ct = default);

    /// <summary>Where the faders are and which keys are held right now.</summary>
    Task<ApiControls> GetControlsAsync(CancellationToken ct = default);

    /// <summary>A message on the dial for a few seconds (T-19).</summary>
    Task NotifyAsync(DialMessageRequest message, CancellationToken ct = default);

    /// <summary>A message that stays on the dial, or (<see cref="DialMessageRequest.Clear"/>) takes it off.</summary>
    Task SetDialStatusAsync(DialMessageRequest message, CancellationToken ct = default);

    /// <summary>Puts a question on the deck; the answer is read with <see cref="GetAskAsync"/>.</summary>
    Task<AskResult> AskAsync(AskRequest question, CancellationToken ct = default);

    Task<AskResult> GetAskAsync(string id, CancellationToken ct = default);

    // the virtual deck: only the test copy answers these
    Task<VirtualDeckInfo> GetVirtualDeckAsync(CancellationToken ct = default);
    Task<VirtualScreen> GetVirtualScreenAsync(CancellationToken ct = default);
    Task<VirtualDone> PressVirtualAsync(VirtualPressRequest request, CancellationToken ct = default);
    Task<VirtualDone> TurnVirtualAsync(VirtualTurnRequest request, CancellationToken ct = default);
    Task<VirtualDone> SlideVirtualAsync(VirtualSlideRequest request, CancellationToken ct = default);
    Task<VirtualDone> AttachVirtualAsync(VirtualAttachRequest request, CancellationToken ct = default);
    Task<VirtualDone> TiltVirtualAsync(VirtualTiltRequest request, CancellationToken ct = default);
}

/// <inheritdoc cref="ILocalApiClient"/>
public sealed class LocalApiClient : ILocalApiClient
{
    private readonly HttpClient _http;

    /// <param name="connection">Port and token of the running app.</param>
    /// <param name="handler">Tests give a fake handler; the CLI uses the default one.</param>
    /// <param name="timeout">How long one call may take (default 10 s: the app answers in milliseconds or not at all).</param>
    /// <param name="assistant">Set by the MCP server: every request then says it comes from an assistant, and the app applies the assistant's limits (<c>assistant</c> or <c>assistant-power</c>).</param>
    public LocalApiClient(ApiConnection connection, HttpMessageHandler? handler = null, TimeSpan? timeout = null, string? assistant = null)
    {
        Connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = new Uri($"http://127.0.0.1:{connection.Port}/");
        _http.Timeout = timeout ?? TimeSpan.FromSeconds(10);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", connection.Token);
        if (!string.IsNullOrEmpty(assistant)) _http.DefaultRequestHeaders.Add(MasterHub.Core.Api.AssistantLimits.Header, assistant);
    }

    public ApiConnection Connection { get; }

    public Task<ApiVersion> GetVersionAsync(CancellationToken ct = default) => SendAsync<ApiVersion>(HttpMethod.Get, "api/version", null, ct);
    public Task<ApiState> GetStateAsync(CancellationToken ct = default) => SendAsync<ApiState>(HttpMethod.Get, "api/state", null, ct);
    public Task<ApiModules> GetModulesAsync(CancellationToken ct = default) => SendAsync<ApiModules>(HttpMethod.Get, "api/modules", null, ct);

    public Task ActivateProfileAsync(string profileId, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, $"api/profiles/{Uri.EscapeDataString(profileId)}/activate", new { }, ct);

    public Task<ControlsResult> SetControlsAsync(string profileId, IReadOnlyList<ControlChange> changes, CancellationToken ct = default) =>
        SendAsync<ControlsResult>(HttpMethod.Post, $"api/profiles/{Uri.EscapeDataString(profileId)}/controls", new ControlsRequest { Controls = changes.ToList() }, ct);

    public Task<CreatedProfile> CreateProfileAsync(string name, CancellationToken ct = default) =>
        SendAsync<CreatedProfile>(HttpMethod.Post, "api/profiles", new NameRequest { Name = name }, ct);

    public Task<PageResult> AddPageAsync(string profileId, string? name, CancellationToken ct = default) =>
        SendAsync<PageResult>(HttpMethod.Post, $"api/profiles/{Uri.EscapeDataString(profileId)}/pages", new NameRequest { Name = name }, ct);

    public Task<PageResult> DeletePageAsync(string profileId, int page, CancellationToken ct = default) =>
        SendAsync<PageResult>(HttpMethod.Delete, $"api/profiles/{Uri.EscapeDataString(profileId)}/pages/{page}", null, ct);

    public Task<ApiApps> GetAppsAsync(CancellationToken ct = default) => SendAsync<ApiApps>(HttpMethod.Get, "api/apps", null, ct);

    public Task SetLightsAsync(string mode, string? color, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "api/lights", new LightsRequest { Mode = mode, Color = color }, ct);

    public Task<SceneResult> SetSceneAsync(string profileId, SceneRequest scene, CancellationToken ct = default) =>
        SendAsync<SceneResult>(HttpMethod.Post, $"api/profiles/{Uri.EscapeDataString(profileId)}/scene", scene, ct);

    public Task<KeyPreviewResult> PreviewKeyAsync(ControlChange change, CancellationToken ct = default) =>
        SendAsync<KeyPreviewResult>(HttpMethod.Post, "api/preview", change, ct);

    public Task<ImageResult> AddImageAsync(ImageRequest request, CancellationToken ct = default) =>
        SendAsync<ImageResult>(HttpMethod.Post, "api/images", request, ct);

    public Task<ApiControls> GetControlsAsync(CancellationToken ct = default) => SendAsync<ApiControls>(HttpMethod.Get, "api/controls", null, ct);

    public Task NotifyAsync(DialMessageRequest message, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "api/notify", message, ct);

    public Task SetDialStatusAsync(DialMessageRequest message, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "api/status", message, ct);

    public Task<AskResult> AskAsync(AskRequest question, CancellationToken ct = default) =>
        SendAsync<AskResult>(HttpMethod.Post, "api/ask", question, ct);

    public Task<AskResult> GetAskAsync(string id, CancellationToken ct = default) =>
        SendAsync<AskResult>(HttpMethod.Get, $"api/ask/{Uri.EscapeDataString(id)}", null, ct);

    public Task PostStateAsync(MasterHub.Core.Status.StateRequest request, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "api/state", request, ct);

    public Task PostAgentAsync(MasterHub.Core.Status.AgentRequest request, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Post, "api/agent", request, ct);

    public Task<JsonElement> GetProfileAsync(string profileId, CancellationToken ct = default) =>
        SendAsync<JsonElement>(HttpMethod.Get, $"api/profiles/{Uri.EscapeDataString(profileId)}", null, ct);

    public Task<VirtualDeckInfo> GetVirtualDeckAsync(CancellationToken ct = default) => SendAsync<VirtualDeckInfo>(HttpMethod.Get, "api/virtual", null, ct);
    public Task<VirtualScreen> GetVirtualScreenAsync(CancellationToken ct = default) => SendAsync<VirtualScreen>(HttpMethod.Get, "api/virtual/screen", null, ct);
    public Task<VirtualDone> PressVirtualAsync(VirtualPressRequest request, CancellationToken ct = default) => VirtualAsync("press", request, ct);
    public Task<VirtualDone> TurnVirtualAsync(VirtualTurnRequest request, CancellationToken ct = default) => VirtualAsync("turn", request, ct);
    public Task<VirtualDone> SlideVirtualAsync(VirtualSlideRequest request, CancellationToken ct = default) => VirtualAsync("slide", request, ct);
    public Task<VirtualDone> AttachVirtualAsync(VirtualAttachRequest request, CancellationToken ct = default) => VirtualAsync("attach", request, ct);
    public Task<VirtualDone> TiltVirtualAsync(VirtualTiltRequest request, CancellationToken ct = default) => VirtualAsync("tilt", request, ct);

    private Task<VirtualDone> VirtualAsync(string what, object request, CancellationToken ct) =>
        SendAsync<VirtualDone>(HttpMethod.Post, "api/virtual/" + what, request, ct);

    public void Dispose() => _http.Dispose();

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body != null) request.Content = JsonContent.Create(body, body.GetType(), options: ApiJson.Options);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            // refused / reset: the files of a closed app can outlive it (a crash), and nothing listens on that port any more
            throw new MasterHubNotRunningException($"MasterHub is not running (nothing answers on port {Connection.Port}).", ex);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException(0, $"MasterHub did not answer within {_http.Timeout.TotalSeconds:0} seconds.");
        }

        using (response)
        {
            string text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw Describe((int)response.StatusCode, text);

            try
            {
                return JsonSerializer.Deserialize<T>(text, ApiJson.Options)
                       ?? throw new ApiException((int)response.StatusCode, "MasterHub sent an empty answer.");
            }
            catch (JsonException ex)
            {
                throw new ApiException((int)response.StatusCode, "MasterHub sent an answer this version does not understand: " + ex.Message);
            }
        }
    }

    /// <summary>Turns an error answer (<c>{ error, errors[], warnings[] }</c>) into one exception that carries the reason the app gave.</summary>
    private static ApiException Describe(int status, string body)
    {
        string message = status switch
        {
            401 => "The app refused the token (it changes at every start: was the app restarted?). Try again.",
            403 => "The app refused the request (host or origin).",
            _ => $"The app answered {status}."
        };
        var errors = new List<string>();
        var warnings = new List<string>();

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String) message = e.GetString() ?? message;
                if (root.TryGetProperty("errors", out var es) && es.ValueKind == JsonValueKind.Array)
                    errors.AddRange(es.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0));
                if (root.TryGetProperty("warnings", out var ws) && ws.ValueKind == JsonValueKind.Array)
                    warnings.AddRange(ws.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0));
            }
        }
        catch (JsonException)
        {
            // not JSON: the generic text above is all there is
        }

        return new ApiException(status, message, errors, warnings);
    }
}
