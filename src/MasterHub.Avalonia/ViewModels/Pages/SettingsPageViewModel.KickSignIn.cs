using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Signing in to Kick, and keeping the token box right while the sign-in renews itself.</summary>
public partial class SettingsPageViewModel
{
    private string _kickTokenShown = "";

    public KickSignInViewModel? KickSignIn { get; private set; }

    public void UseKickSignIn(KickSignIn signIn)
    {
        var stored = _profileService.GetKickSettings();
        KickSignIn = new KickSignInViewModel(signIn, _systemControl, OnKickSignedIn) { ClientId = stored.ClientId, ClientSecret = stored.ClientSecret };
    }

    private void OnKickSignedIn(string clientId, string clientSecret, KickTokens tokens)
    {
        KickAuthToken = _kickTokenShown = tokens.AccessToken;
        _profileService.SaveKickSettings(new KickSettingsModel
        {
            Channel = KickChannel?.Trim() ?? "",
            BotUsername = KickBotUsername?.Trim() ?? "",
            AuthToken = tokens.AccessToken,
            RefreshToken = tokens.RefreshToken,
            ClientId = clientId,
            ClientSecret = clientSecret,
            AutoConnect = KickAutoConnect
        });
    }

    /// <summary>A box that still holds what was loaded must not put an already renewed token back.</summary>
    private string KickTokenToSave()
    {
        string typed = KickAuthToken?.Trim() ?? "";
        if (typed == _kickTokenShown) KickAuthToken = typed = _profileService.GetKickSettings().AuthToken;
        return _kickTokenShown = typed;
    }
}
