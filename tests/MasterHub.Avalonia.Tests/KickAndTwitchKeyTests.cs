using System.Net;
using System.Reflection;
using System.Text;
using System.Web;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>The keys for a Kick or Twitch stream, and the sign-in to Kick in the settings.</summary>
public sealed class KickAndTwitchKeyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_kickui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static KeyAssignmentModel K(DeckActionType action, string parameter = "") => new() { Action = action, ActionParameter = parameter };

    /// <summary>The first argument of each call.</summary>
    private static object?[] First<T>(LiveProxy<T> service, string call) where T : class =>
        service.Calls.Where(c => c.Name == call).Select(c => c.Args[0]).ToArray();

    [AvaloniaFact]
    public void TheKeys_PassWhatTheyWereGiven()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Stream", new[]
        {
            K(DeckActionType.KickSetTitle, "Ranked"), K(DeckActionType.KickSetCategory, "Rust"), K(DeckActionType.KickAdBreak, "60"),
            K(DeckActionType.KickAdBreak), K(DeckActionType.TwitchChatFollowersOnly, "10"), K(DeckActionType.TwitchChatFollowersOnly)
        }));

        for (int i = 0; i < 6; i++) rig.Canvas.ExecuteKeyAction(rig.Key(i));

        Assert.Equal("Ranked", First(rig.Kick, "SetStreamTitleAsync").Single());
        Assert.Equal("Rust", First(rig.Kick, "SetStreamCategoryAsync").Single());
        Assert.Equal(new object?[] { 60, 30 }, First(rig.Kick, "RunAdBreakAsync"));
        Assert.Equal(new object?[] { 10, 0 }, First(rig.Twitch, "ToggleFollowersOnlyAsync"));
        Assert.All(Enumerable.Range(0, 6), i => Assert.True(rig.Key(i).RequiresActionParameter));
    }

    [AvaloniaFact]
    public void ViewersAsASource_AskForAChannel()
    {
        var key = new KeyItemViewModel { Index = 0, AssignedAction = DeckActionType.LiveValue };
        var editor = key.LiveEditor;
        Assert.False(editor.ShowsChannel);

        editor.SelectedSource = editor.Sources.First(s => s.Kind == MasterHub.Core.LiveValues.LiveValueSourceKind.KickViewers);
        editor.Channel = "ann";

        Assert.True(editor.ShowsChannel);
        Assert.Equal("ann", key.ToLiveModel()!.Channel);
        Shot.Render(new MasterHub.Avalonia.Views.Inspector.LiveValueEditorView { DataContext = editor }, "live_viewers", 360, 420);
    }

    [AvaloniaFact]
    public void ObsAsASource_StartsWithSensibleLimits_AndLeavesTheUsersOwnAlone()
    {
        var key = new KeyItemViewModel { Index = 0, AssignedAction = DeckActionType.LiveValue };
        var editor = key.LiveEditor;
        void Source(MasterHub.Core.LiveValues.LiveValueSourceKind kind) => editor.SelectedSource = editor.Sources.First(s => s.Kind == kind);
        void Stat(MasterHub.Core.Integrations.Obs.ObsStat stat) => editor.SelectedObsStat = editor.ObsStats.First(s => s.Stat == stat);

        Source(MasterHub.Core.LiveValues.LiveValueSourceKind.Obs);
        Assert.True(editor.ShowsObs);
        Assert.Equal((5, "1", "5", true), (editor.RefreshSeconds, editor.WarnAtText, editor.AlertAtText, editor.WorseWhenHigher));

        Stat(MasterHub.Core.Integrations.Obs.ObsStat.FreeSpace);
        Assert.Equal(("20", "5", false), (editor.WarnAtText, editor.AlertAtText, editor.WorseWhenHigher));
        Stat(MasterHub.Core.Integrations.Obs.ObsStat.Fps);
        Assert.Equal(("", ""), (editor.WarnAtText, editor.AlertAtText));

        editor.WorseWhenHigher = false;
        editor.WarnAtText = "55";
        Stat(MasterHub.Core.Integrations.Obs.ObsStat.DroppedFrames);
        Assert.Equal(("55", ""), (editor.WarnAtText, editor.AlertAtText));
        Assert.Equal(MasterHub.Core.Integrations.Obs.ObsStat.DroppedFrames, key.ToLiveModel()!.ObsStat);
        Shot.Render(new MasterHub.Avalonia.Views.Inspector.LiveValueEditorView { DataContext = editor }, "live_obs", 360, 440);

        Source(MasterHub.Core.LiveValues.LiveValueSourceKind.WebAddress);
        Assert.Equal(60, editor.RefreshSeconds);   // not every 5 seconds
    }

    [AvaloniaFact]
    public void LeavingTheVoiceChannel_AsksDiscord()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Voice", new[] { K(DeckActionType.DiscordLeaveVoiceChannel) }));

        rig.Canvas.ExecuteKeyAction(rig.Key(0));
        Assert.Single(rig.Discord.Log("LeaveVoiceChannelAsync"));
        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LastActionFailed), "Discord did not answer, and the key says nothing");
    }

    [AvaloniaFact]
    public void FollowersOnly_ShowsWhatTwitchReports()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Chat", new[] { K(DeckActionType.TwitchChatFollowersOnly) }));

        rig.Twitch.Values["IsFollowersOnly"] = true;
        rig.Twitch.Raise("FollowersOnlyStateChanged", true);
        DeckRig.Pump();

        Assert.True(rig.Key(0).IsActiveToggleState);
    }

    /// <summary>These services answer with a record that says "no": it used to pass for a success.</summary>
    [AvaloniaFact]
    public void ARefusedClip_Marker_Raid_OrAd_MarksTheKey_WithTheReason()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Refused", new[]
        {
            K(DeckActionType.TwitchCreateClip), K(DeckActionType.TwitchCreateMarker), K(DeckActionType.TwitchStartRaid, "ann"),
            K(DeckActionType.TwitchRunCommercial), K(DeckActionType.KickCreateClip), K(DeckActionType.TwitchSnoozeAd)
        }));
        rig.Twitch.Values["CreateClipAsync"] = Task.FromResult<TwitchClipResult?>(new(false, null, null, "no clip"));
        rig.Twitch.Values["CreateStreamMarkerAsync"] = Task.FromResult<TwitchMarkerResult?>(new(false, null, 0, null, "no marker"));
        rig.Twitch.Values["StartRaidAsync"] = Task.FromResult(new TwitchRaidResult(false, null, "no raid"));
        rig.Twitch.Values["StartCommercialAsync"] = Task.FromResult(new TwitchCommercialResult(false, 0, 0, null));
        rig.Kick.Values["CreateClipAsync"] = Task.FromResult<KickClipResult?>(new(false, null, null, "no kick clip"));
        rig.Twitch.Values["SnoozeNextAdAsync"] = Task.FromResult(ActionResult.Failed("no ad"));

        for (int i = 0; i < 6; i++) rig.Canvas.ExecuteKeyAction(rig.Key(i));
        Assert.True(DeckRig.PumpUntil(() => Enumerable.Range(0, 6).All(i => rig.Key(i).LastActionFailed)), "a key without the failure mark");

        rig.Twitch.Values["CreateClipAsync"] = Task.FromResult<TwitchClipResult?>(new(true, "1", "https://clips.twitch.tv/1", null));
        rig.Canvas.ExecuteKeyAction(rig.Key(0));
        Assert.True(DeckRig.PumpUntil(() => !rig.Key(0).LastActionFailed), "a clip that worked keeps the mark");
    }

    private sealed class Tokens : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"access_token\":\"a1\",\"refresh_token\":\"r1\"}", Encoding.UTF8, "application/json")
            });
    }

    /// <summary>A browser that allows the access at once.</summary>
    public class Allowing : DispatchProxy
    {
        public readonly List<string> Pages = new();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name != nameof(MasterHub.Core.SystemControl.ISystemControlService.OpenWebsite)) return null;
            string page = (string)args![0]!;
            Pages.Add(page);
            var query = HttpUtility.ParseQueryString(new Uri(page).Query);
            _ = Task.Run(async () =>
            {
                using var browser = new HttpClient();
                await browser.GetAsync($"{query["redirect_uri"]}?code=c&state={query["state"]}");
            });
            return null;
        }
    }

    [AvaloniaFact]
    public async Task TheSignIn_IsKept_AndSavingTheCardLater_DoesNotPutAnOldTokenBack()
    {
        var main = StudioShotTests.BuildMain(_dir, NavigationPage.Settings);
        var page = (SettingsPageViewModel)typeof(MainViewModel).GetField("_settings", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
        var system = DispatchProxy.Create<MasterHub.Core.SystemControl.ISystemControlService, Allowing>();
        typeof(SettingsPageViewModel).GetField("_systemControl", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(page, system);

        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        page.UseKickSignIn(new KickSignIn(new HttpClient(new Tokens()), port));
        page.KickChannel = "me";

        await page.KickSignIn!.SignInCommand.ExecuteAsync(null);
        Assert.Empty(((Allowing)(object)system).Pages);                                    // no app data: nothing is opened
        Assert.Equal(LocalizationService.Instance.GetString("Kick_SignInNeedsApp", ""), page.KickSignIn.Message);

        page.KickSignIn.ClientId = "cid";
        page.KickSignIn.ClientSecret = "secret";
        await page.KickSignIn.SignInCommand.ExecuteAsync(null);
        Assert.StartsWith("https://id.kick.com/oauth/authorize?", Assert.Single(((Allowing)(object)system).Pages));

        var stored = new ProfileService(_dir, new SecretProtectionService()).GetKickSettings();
        Assert.Equal(("a1", "r1", "me", "cid", "secret"), (stored.AuthToken, stored.RefreshToken, stored.Channel, stored.ClientId, stored.ClientSecret));

        var used = (IProfileService)typeof(SettingsPageViewModel).GetField("_profileService", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(page)!;
        used.SaveKickSettings(new KickSettingsModel { Channel = "me", ClientId = "cid", ClientSecret = "secret", AuthToken = "a2", RefreshToken = "r2" });
        page.SaveKickSettingsCommand.Execute(null);
        var after = used.GetKickSettings();
        Assert.Equal(("a2", "r2", "cid", "secret"), (after.AuthToken, after.RefreshToken, after.ClientId, after.ClientSecret));

        Shot.Render(new MasterHub.Avalonia.Views.Pages.KickSettingsCardView { DataContext = page }, "settings_kick", 760, 640);
    }
}
