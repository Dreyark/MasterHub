using System.Net.Http;

namespace MasterHub.Core.Integrations.Twitch;

/// <summary>Sends Twitch API calls with the latest token and repeats one once when its token has run out.</summary>
public sealed class TwitchTokenHandler : RenewingTokenHandler
{
    public TwitchTokenHandler(ITwitchTokenSource tokens, HttpMessageHandler inner)
        : base("api.twitch.tv", tokens.Latest, tokens.RefreshAsync, inner)
    {
    }
}
