using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Integrations.Vlc;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Notices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.Status;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>A status key on the canvas follows the status board (T-25).</summary>
public sealed class AppStatusKeyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_appstatus_" + Guid.NewGuid().ToString("N"));
    private readonly StatusBoard _board = new();
    private readonly KeyMotionUiTests.FakeAnimator _animator = new();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private CanvasViewModel Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), _animator, F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles,
            statusBoard: _board)
        {
            Notices = new NoticeCenter()
        };
        canvas.ApplyProfile(profiles.GetActiveProfile());
        return canvas;
    }

    [AvaloniaFact]
    public void TheCard_ListsWhoReports_PutsAKey_AndClears()
    {
        var canvas = Create();
        using var card = new MasterHub.Avalonia.ViewModels.Pages.YourAppsCardViewModel(_board, canvas.PutAppStatusKey, "cli.exe");
        Assert.True(card.IsEmpty);

        Report(AppState.Waiting);
        _board.Set(new StatusItem("ci", "build", AppState.Working, "Build 12", "compiling", null, DateTime.UtcNow));
        _board.Set(new StatusItem("ci", "deploy", AppState.Done, "Deploy", null, null, DateTime.UtcNow));
        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "ci", "Claude Code" }, card.Apps.Select(a => a.Name));
        Assert.Equal("Deploy", card.Apps[0].Detail);
        Assert.Equal(2, card.Apps[0].Summary.Split(", ").Length);
        Shot.Render(new MasterHub.Avalonia.Views.Pages.YourAppsCardView { DataContext = card }, "settings_your_apps", 620, 320);

        canvas.Keys[0].CustomTitle = "taken";
        card.PutOnKeyCommand.Execute(card.Apps[0]);

        Assert.Equal(DeckActionType.AppStatus, canvas.Keys[1].AssignedAction);
        Assert.Equal("ci", canvas.Keys[1].ActionParameter);
        Assert.Contains("2", card.Status);

        card.ClearCommand.Execute(card.Apps[0]);
        Assert.Equal(new[] { "claude" }, card.Apps.Select(a => a.Source));
    }

    private void Report(AppState state) => _board.Set(new StatusItem("claude", "s1", state, "site", null, null, DateTime.UtcNow));

    [AvaloniaFact]
    public void TheKey_FollowsTheBoard_AndKeepsAWaitingStateVisible()
    {
        var canvas = Create();
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.AppStatus;
        Assert.Equal("", key.ActionParameter);
        Assert.Null(key.AppStatusBackground);

        Report(AppState.Working);
        canvas.EvaluateLooks();
        byte[] working = key.RenderedJpegBytes!;
        Assert.Equal("site", key.AppStatusSubtitle);
        Assert.False(key.AppStatusWaiting);

        Assert.Empty(_animator.Running);

        Report(AppState.Waiting);
        canvas.EvaluateLooks();

        Assert.True(key.AppStatusWaiting);
        Assert.Equal("#B45309", key.RenderBackgroundHex);
        Assert.Contains(0, _animator.Running);   // it pulses without an animation of its own
        Assert.True(canvas.IsLookTimerRunning);

        Report(AppState.Done);
        canvas.EvaluateLooks();

        Assert.Empty(_animator.Running);
        Assert.NotEqual(working, key.RenderedJpegBytes);
    }

    [AvaloniaFact]
    public void ATypedTitleStays_AndAnotherActionDropsTheState()
    {
        var canvas = Create();
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.AppStatus;
        key.CustomTitle = "Claude";
        Report(AppState.Done);
        canvas.EvaluateLooks();

        Assert.Null(key.AppStatusTitle);
        Assert.StartsWith("✓", key.AppStatusSubtitle);

        key.AssignedAction = DeckActionType.MediaStop;

        Assert.Null(key.AppStatusSubtitle);
        Assert.Null(key.AppStatusBackground);
    }
}
