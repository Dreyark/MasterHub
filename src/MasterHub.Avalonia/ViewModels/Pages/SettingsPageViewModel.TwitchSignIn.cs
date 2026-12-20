using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Signing in to Twitch with a code, and keeping the token box right while the sign-in renews itself.</summary>
public partial class SettingsPageViewModel
{
    private string _twitchTokenShown = "";

    public TwitchSignInViewModel? TwitchSignIn { get; private set; }

    public void UseTwitchSignIn(TwitchDeviceAuth auth) =>
        TwitchSignIn = new TwitchSignInViewModel(auth, _systemControl, () => TwitchClientId ?? "", OnTwitchSignedIn);

    private void OnTwitchSignedIn(string clientId, TwitchTokens tokens)
    {
        TwitchClientId = clientId;
        TwitchOAuthToken = _twitchTokenShown = tokens.AccessToken;
        _profileService.SaveTwitchSettings(new TwitchSettingsModel
        {
            Channel = TwitchChannel?.Trim() ?? "",
            BotUsername = TwitchBotUsername?.Trim() ?? "",
            OAuthToken = tokens.AccessToken,
            RefreshToken = tokens.RefreshToken,
            ClientId = clientId,
            AutoConnect = TwitchAutoConnect
        });
    }

    /// <summary>A box that still holds what was loaded must not put an already renewed token back.</summary>
    private string TwitchTokenToSave()
    {
        string typed = TwitchOAuthToken?.Trim() ?? "";
        if (typed == _twitchTokenShown) TwitchOAuthToken = typed = _profileService.GetTwitchSettings().OAuthToken;
        return _twitchTokenShown = typed;
    }
}
