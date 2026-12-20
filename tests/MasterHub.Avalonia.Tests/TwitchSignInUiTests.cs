using System.Net;
using System.Reflection;
using System.Text;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;

namespace MasterHub.UiTests;

/// <summary>Settings → Twitch → "Sign in with a code".</summary>
public sealed class TwitchSignInUiTests : IDisposable
{
    public class Opened : DispatchProxy
    {
        public readonly List<string> Pages = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(ISystemControlService.OpenWebsite)) Pages.Add((string)args![0]!);
            return null;
        }
    }

    private sealed class Answering(Func<string, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, json) = answer(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_twitchui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static TwitchDeviceAuth Auth(string address) => new(new HttpClient(new Answering(path => path.EndsWith("/device")
            ? (HttpStatusCode.OK, $"{{\"device_code\":\"dev\",\"user_code\":\"ABCD-EFGH\",\"verification_uri\":\"{address}\",\"expires_in\":60,\"interval\":1}}")
            : (HttpStatusCode.OK, "{\"access_token\":\"a1\",\"refresh_token\":\"r1\"}"))), (_, _) => Task.CompletedTask);

    [AvaloniaFact]
    public async Task OnlyAPageOfTwitch_IsOpened_AndNothingIsAskedWithoutAClientId()
    {
        var system = DispatchProxy.Create<ISystemControlService, Opened>();
        var opened = (Opened)(object)system;
        string clientId = "";
        var received = new List<TwitchTokens>();

        var signIn = new TwitchSignInViewModel(Auth("https://www.twitch.tv/activate"), system, () => clientId, (_, t) => received.Add(t));
        await signIn.SignInCommand.ExecuteAsync(null);
        Assert.NotEqual("", signIn.Message);
        Assert.Empty(opened.Pages);

        clientId = "cid";
        await signIn.SignInCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "https://www.twitch.tv/activate" }, opened.Pages);
        Assert.Equal(new TwitchTokens("a1", "r1"), Assert.Single(received));
        Assert.False(signIn.IsWaiting);

        var elsewhere = new TwitchSignInViewModel(Auth("https://twitch.tv.example.com/activate"), system, () => "cid", (_, _) => { });
        await elsewhere.SignInCommand.ExecuteAsync(null);
        Assert.Single(opened.Pages);
    }

    [AvaloniaFact]
    public async Task TheSignIn_IsKept_AndSavingTheCardLater_DoesNotPutAnOldTokenBack()
    {
        var main = StudioShotTests.BuildMain(_dir, NavigationPage.Settings);
        var page = (SettingsPageViewModel)typeof(MainViewModel).GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
        page.UseTwitchSignIn(Auth("https://www.twitch.tv/activate"));
        page.TwitchChannel = "me";
        page.TwitchClientId = "cid";

        await page.TwitchSignIn!.SignInCommand.ExecuteAsync(null);

        var profiles = new ProfileService(_dir, new SecretProtectionService());
        Assert.Equal(("a1", "r1", "me"), (profiles.GetTwitchSettings().OAuthToken, profiles.GetTwitchSettings().RefreshToken, profiles.GetTwitchSettings().Channel));
        Assert.Equal("a1", page.TwitchOAuthToken);

        // the sign-in is renewed behind the card's back; the box still shows the first token
        var used = (IProfileService)typeof(SettingsPageViewModel).GetField("_profileService", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)!;
        used.SaveTwitchSettings(new TwitchSettingsModel { Channel = "me", ClientId = "cid", OAuthToken = "a2", RefreshToken = "r2" });
        page.SaveTwitchSettingsCommand.Execute(null);
        Assert.Equal(("a2", "r2"), (used.GetTwitchSettings().OAuthToken, used.GetTwitchSettings().RefreshToken));
        Assert.Equal("a2", page.TwitchOAuthToken);

        Shot.Render(new MasterHub.Avalonia.Views.Pages.TwitchSettingsCardView { DataContext = page }, "settings_twitch", 760, 520);
    }
}
