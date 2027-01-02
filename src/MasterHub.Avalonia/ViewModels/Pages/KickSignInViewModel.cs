using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Localization;
using MasterHub.Core.SystemControl;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Settings → Kick → "Sign in": opens Kick in the browser and waits until it comes back.</summary>
public sealed partial class KickSignInViewModel : ObservableObject, IDisposable
{
    private readonly KickSignIn _signIn;
    private readonly ISystemControlService _system;
    private readonly Action<string, string, KickTokens> _signedIn;
    private CancellationTokenSource? _cancel;

    [ObservableProperty] private string _clientId = "";
    [ObservableProperty] private string _clientSecret = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isWaiting;

    /// <param name="signedIn">Takes the Client ID and secret used, and the tokens.</param>
    public KickSignInViewModel(KickSignIn signIn, ISystemControlService system, Action<string, string, KickTokens> signedIn)
    {
        _signIn = signIn;
        _system = system;
        _signedIn = signedIn;
    }

    /// <summary>What has to stand as the Redirect URL in the Kick app.</summary>
    public string RedirectAddress => _signIn.RedirectAddress;

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsWaiting) return;
        string id = ClientId.Trim(), secret = ClientSecret.Trim();
        if (id.Length == 0 || secret.Length == 0)
        {
            Message = Text("Kick_SignInNeedsApp");
            return;
        }

        var cancel = _cancel = new CancellationTokenSource();
        IsWaiting = true;
        Message = Text("Kick_SignInWaiting");
        try
        {
            var (outcome, tokens) = await _signIn.SignInAsync(id, secret, _system.OpenWebsite, cancel.Token);
            if (tokens != null) _signedIn(id, secret, tokens);
            Message = outcome switch
            {
                KickSignInOutcome.SignedIn => Text("Twitch_SignInDone"),
                KickSignInOutcome.TimedOut => Text("Kick_SignInTimedOut"),
                KickSignInOutcome.Denied => Text("Kick_SignInDenied"),
                KickSignInOutcome.PortTaken => Text("Kick_SignInPortTaken"),
                _ => Text("Kick_SignInRefused")
            };
        }
        catch (OperationCanceledException)
        {
            Message = "";
        }
        finally
        {
            IsWaiting = false;
            _cancel = null;
            cancel.Dispose();
        }
    }

    [RelayCommand]
    private void Cancel() => _cancel?.Cancel();

    private static string Text(string key) => LocalizationService.Instance.GetString(key, key);

    public void Dispose() => Cancel();
}
