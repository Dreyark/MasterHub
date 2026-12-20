using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Avalonia.Views.Inspector;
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
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>A multi-state key on the canvas: a press runs what the key shows and shows the next state.</summary>
public sealed class MultiStateKeyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_multi_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private (CanvasViewModel Canvas, RecordingProxy<ISystemControlService> System, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var (system, log) = RecordingProxy<ISystemControlService>.Create();
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), system,
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles)
        {
            Notices = new NoticeCenter()
        };
        canvas.ApplyProfile(profiles.GetActiveProfile());
        log.Clear();
        return (canvas, log, profiles);
    }

    private static KeyItemViewModel MultiKey(CanvasViewModel canvas)
    {
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.MultiState;
        Assert.True(key.AssignStateAction(0, DeckActionType.MediaNext));
        Assert.True(key.AssignStateAction(1, DeckActionType.MediaPrevious));
        return key;
    }

    private static string[] Sent(RecordingProxy<ISystemControlService> system) =>
        system.Calls.Select(c => c.Name).Where(n => n is "NextTrack" or "PreviousTrack").ToArray();

    [AvaloniaFact]
    public void ANewKey_HasTwoStates_AndNoCommonLabel()
    {
        var (canvas, _, _) = Create();
        canvas.Keys[0].AssignedAction = DeckActionType.MultiState;

        Assert.Equal(2, canvas.Keys[0].StateItems.Count);
        Assert.Equal("", canvas.Keys[0].CustomTitle);
        Assert.False(canvas.Keys[0].CanRemoveState);
    }

    [AvaloniaFact]
    public void EachPress_RunsTheShownState_AndShowsTheNext()
    {
        var (canvas, system, _) = Create();
        var key = MultiKey(canvas);
        byte[] first = key.RenderedJpegBytes!;

        canvas.ExecuteKeyAction(key);
        Assert.Equal(1, key.StateIndex);
        Assert.NotEqual(first, key.RenderedJpegBytes);

        canvas.ExecuteKeyAction(key);
        canvas.ExecuteKeyAction(key);

        Assert.Equal(new[] { "NextTrack", "PreviousTrack", "NextTrack" }, Sent(system));
        Assert.Equal(1, key.StateIndex);
        Assert.True(key.StateItems[1].IsCurrent);
    }

    [AvaloniaFact]
    public void TheShownState_IsKeptWhenThePageChanges()
    {
        var (canvas, _, _) = Create();
        canvas.ExecuteKeyAction(MultiKey(canvas));

        canvas.AddNewPage();
        Assert.Equal(DeckActionType.None, canvas.Keys[0].AssignedAction);
        canvas.SwitchToPage(0);

        Assert.Equal(DeckActionType.MultiState, canvas.Keys[0].AssignedAction);
        Assert.Equal(1, canvas.Keys[0].StateIndex);
    }

    [AvaloniaFact]
    public void TheStates_ComeBackWithTheProfile()
    {
        var (canvas, _, profiles) = Create();
        var key = MultiKey(canvas);
        key.StateItems[0].Title = "Next";
        key.AddStateCommand.Execute(null);
        canvas.AddNewPage();   // saves the page being left

        var (other, _, _) = Create();
        var states = other.Keys[0].MultiState.States;

        Assert.Equal(3, states.Count);
        Assert.Equal(("Next", DeckActionType.MediaNext), (states[0].Title, states[0].Action));
    }

    [AvaloniaFact]
    public void AStateCanBeShownMovedAndRemoved()
    {
        var (canvas, _, _) = Create();
        var key = MultiKey(canvas);
        key.AddStateCommand.Execute(null);

        key.ShowStateCommand.Execute(key.StateItems[2]);
        Assert.Equal(2, key.StateIndex);

        key.MoveStateUpCommand.Execute(key.StateItems[1]);
        Assert.Equal(DeckActionType.MediaPrevious, key.StateItems[0].Action);

        key.RemoveStateCommand.Execute(key.StateItems[2]);
        Assert.Equal(2, key.StateItems.Count);
    }

    [AvaloniaFact]
    public void ShuttingDownTheComputer_CannotBePutIntoAState()
    {
        var (canvas, _, _) = Create();
        var key = MultiKey(canvas);

        Assert.False(key.AssignStateAction(0, DeckActionType.SystemShutdown));
        Assert.False(key.AssignGestureAction(1, DeckActionType.MultiState));
        Assert.Equal(DeckActionType.MediaNext, key.StateItems[0].Action);
    }

    [AvaloniaFact]
    public void AStateWithAPicture_IsDrawnWithIt()
    {
        var (canvas, _, _) = Create();
        var key = MultiKey(canvas);
        key.StateItems[0].Title = key.StateItems[1].Title = "x";
        key.StateItems[1].Step.BackgroundColorHex = "";
        byte[] plain = key.RenderedJpegBytes!;

        key.StateItems[0].SetPicture(Picture());

        Assert.Equal("", key.StateItems[0].PictureError);
        Assert.True(key.StateItems[0].HasPicture);
        Assert.NotNull(key.StateItems[0].Picture);
        byte[] pictured = key.RenderedJpegBytes!;
        Assert.NotEqual(plain, pictured);

        canvas.ExecuteKeyAction(key);                       // the other state has no picture
        Assert.NotEqual(pictured, key.RenderedJpegBytes);

        key.StateItems[0].SetPicture(null);
        Assert.False(key.StateItems[0].HasPicture);
        Assert.Null(key.StateItems[0].Picture);
    }

    [AvaloniaFact]
    public void AFileThatIsNoPicture_IsNotTaken()
    {
        var (canvas, _, _) = Create();
        var key = MultiKey(canvas);
        Directory.CreateDirectory(_dir);
        string text = Path.Combine(_dir, "notes.png");
        File.WriteAllText(text, "not a picture");

        key.StateItems[0].SetPicture(text);

        Assert.False(key.StateItems[0].HasPicture);
        Assert.NotEqual("", key.StateItems[0].PictureError);
    }

    private string Picture()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "state.png");
        using var bitmap = new SkiaSharp.SKBitmap(144, 144);
        using (var draw = new SkiaSharp.SKCanvas(bitmap))
        {
            draw.Clear(SkiaSharp.SKColors.Orange);
            using var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Navy };
            draw.DrawCircle(72, 72, 48, paint);
        }
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [AvaloniaFact]
    public void TheInspector_ShowsTheStates()
    {
        var (canvas, _, _) = Create();
        var key = MultiKey(canvas);
        key.StateItems[0].Title = "Play";
        key.StateItems[0].SetPicture(Picture());

        Shot.Render(new KeyMultiStateSettingsView { DataContext = key }, "inspector_multistate", 340, 640);
    }
}
