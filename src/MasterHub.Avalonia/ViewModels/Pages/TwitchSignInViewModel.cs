using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Localization;
using MasterHub.Core.SystemControl;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Settings → Twitch → "Sign in": shows the code, opens Twitch and waits for the answer.</summary>
public sealed partial class TwitchSignInViewModel : ObservableObject, IDisposable
{
    private readonly TwitchDeviceAuth _auth;
    private readonly ISystemControlService _system;
    private readonly Func<string> _clientId;
    private readonly Action<string, TwitchTokens> _signedIn;
    private CancellationTokenSource? _cancel;

    [ObservableProperty] private string _code = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isWaiting;

    /// <param name="clientId">What the Client ID box holds now.</param>
    /// <param name="signedIn">Takes the Client ID used and the tokens.</param>
    public TwitchSignInViewModel(TwitchDeviceAuth auth, ISystemControlService system, Func<string> clientId, Action<string, TwitchTokens> signedIn)
    {
        _auth = auth;
        _system = system;
        _clientId = clientId;
        _signedIn = signedIn;
    }

    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsWaiting) return;
        string clientId = _clientId().Trim();
        if (clientId.Length == 0)
        {
            Message = Text("Twitch_SignInNeedsClientId", "Enter the Client ID first.");
            return;
        }

        var cancel = _cancel = new CancellationTokenSource();
        IsWaiting = true;
        Code = "";
        Message = "";
        try
        {
            var code = await _auth.StartAsync(clientId, cancel.Token);
            if (code == null)
            {
                Message = Text("Twitch_SignInRefused", "Twitch refused. Check the Client ID; the app must be of the Public type.");
                return;
            }

            Code = code.UserCode;
            Message = Text("Twitch_SignInEnterCode", "Enter this code on twitch.tv/activate and allow access.");
            if (IsTwitchPage(code.VerificationUri)) _system.OpenWebsite(code.VerificationUri);

            var tokens = await _auth.WaitAsync(clientId, code, cancel.Token);
            Code = "";
            if (tokens == null)
            {
                Message = Text("Twitch_SignInNotAllowed", "Not signed in: access was not allowed or the code ran out.");
                return;
            }
            _signedIn(clientId, tokens);
            Message = Text("Twitch_SignInDone", "Signed in. The sign-in renews itself.");
        }
        catch (OperationCanceledException)
        {
            Message = "";
        }
        finally
        {
            Code = "";
            IsWaiting = false;
            _cancel = null;
            cancel.Dispose();
        }
    }

    [RelayCommand]
    private void Cancel() => _cancel?.Cancel();

    /// <summary>The address comes from the network: only a page of Twitch itself is opened.</summary>
    internal static bool IsTwitchPage(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host is "twitch.tv" or "www.twitch.tv";

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    public void Dispose() => Cancel();
}
