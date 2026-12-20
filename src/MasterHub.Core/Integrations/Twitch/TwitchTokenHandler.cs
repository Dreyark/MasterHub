using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>Sends Twitch API calls with the latest token and repeats one once when its token has run out.</summary>
public sealed class TwitchTokenHandler : DelegatingHandler
{
    private readonly ITwitchTokenSource _tokens;

    public TwitchTokenHandler(ITwitchTokenSource tokens, HttpMessageHandler inner) : base(inner) => _tokens = tokens;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var auth = request.Headers.Authorization;
        if (auth?.Parameter is not { Length: > 0 } token || request.RequestUri?.Host != "api.twitch.tv")
        {
            return await base.SendAsync(request, cancellationToken);
        }

        string latest = _tokens.Latest(token);
        if (latest != token) request.Headers.Authorization = new AuthenticationHeaderValue(auth.Scheme, latest);
        if (request.Content != null) await request.Content.LoadIntoBufferAsync(cancellationToken);

        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized) return response;

        string? renewed = await _tokens.RefreshAsync(latest, cancellationToken);
        if (renewed == null) return response;

        using var again = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content };
        foreach (var header in request.Headers) again.Headers.TryAddWithoutValidation(header.Key, header.Value);
        again.Headers.Authorization = new AuthenticationHeaderValue(auth.Scheme, renewed);

        response.Dispose();
        return await base.SendAsync(again, cancellationToken);
    }
}
