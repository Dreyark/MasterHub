using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations;

/// <summary>Sends the API calls of one host with the latest token and repeats one once when its token has run out.</summary>
public class RenewingTokenHandler : DelegatingHandler
{
    private readonly string _host;
    private readonly Func<string, string> _latest;
    private readonly Func<string, CancellationToken, Task<string?>> _renew;

    /// <param name="latest">The token to send in place of the one a call carries.</param>
    /// <param name="renew">A new token for one that was turned down, or <c>null</c> when there is none.</param>
    public RenewingTokenHandler(string host, Func<string, string> latest, Func<string, CancellationToken, Task<string?>> renew, HttpMessageHandler inner)
        : base(inner)
    {
        _host = host;
        _latest = latest;
        _renew = renew;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var auth = request.Headers.Authorization;
        if (auth?.Parameter is not { Length: > 0 } token || request.RequestUri?.Host != _host)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        string latest = _latest(token);
        if (latest != token) request.Headers.Authorization = new AuthenticationHeaderValue(auth.Scheme, latest);
        if (request.Content != null) await request.Content.LoadIntoBufferAsync(cancellationToken);

        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized) return response;

        string? renewed = await _renew(latest, cancellationToken);
        if (renewed == null) return response;

        using var again = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content };
        foreach (var header in request.Headers) again.Headers.TryAddWithoutValidation(header.Key, header.Value);
        again.Headers.Authorization = new AuthenticationHeaderValue(auth.Scheme, renewed);

        response.Dispose();
        return await base.SendAsync(again, cancellationToken);
    }
}
