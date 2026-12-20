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
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;

namespace MasterHub.UiTests;

/// <summary>Moving keys on the canvas (T-21d): started once, limited per page, stopped when switched off.</summary>
public sealed class KeyMotionUiTests : IDisposable
{
    internal sealed class FakeAnimator : IAnimatedKeyRenderer
    {
        public HashSet<int> Running { get; } = new();
        public List<int> Started { get; } = new();

        public void PlayFrames(int keyIndex, IReadOnlyList<byte[]> frames, int fps = 10)
        {
            Started.Add(keyIndex);
            Running.Add(keyIndex);
        }

        public void StopAnimation(int keyIndex) => Running.Remove(keyIndex);
        public void StopAllAnimations() => Running.Clear();
        public bool IsAnimating(int keyIndex) => Running.Contains(keyIndex);
        public void PlayGif(int keyIndex, string gifPath, int fps = 10) { }
        public void PlayMedia(int keyIndex, string mediaPath, int fps = 10) { }
        public void PlayMedia(int keyIndex, string mediaPath, int fps, string fitMode, int scale, int offsetX, int offsetY) { }
        public void SetPaused(bool paused) { }
        public int GetFrameCount(int keyIndex) => 0;
        public void Dispose() { }
        public event Action<int, int>? FrameRendered { add { } remove { } }
        public event Action<int, int, byte[]>? FrameRenderedWithJpeg { add { } remove { } }
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_motion_" + Guid.NewGuid().ToString("N"));
    private readonly FakeAnimator _animator = new();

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
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles)
        {
            Notices = new NoticeCenter()
        };
        canvas.ApplyProfile(profiles.GetActiveProfile());
        return canvas;
    }

    [AvaloniaFact]
    public void AnUnchangedKey_IsNotStartedAgain_AndStopsWhenSwitchedOff()
    {
        var canvas = Create();
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.MediaNext;

        key.MotionIndex = (int)KeyMotionKind.Pulse;
        canvas.RenderKeyVisual(key, sendToHardware: true);
        canvas.RenderKeyVisual(key, sendToHardware: true);

        Assert.Single(_animator.Started);
        key.MotionIndex = (int)KeyMotionKind.None;
        Assert.Empty(_animator.Running);
    }

    [AvaloniaFact]
    public void OnlyFourKeysOfAPageMove_TheFirstOnes()
    {
        var canvas = Create();
        foreach (int i in new[] { 1, 2, 3, 4, 5 }) canvas.Keys[i].MotionIndex = (int)KeyMotionKind.Glow;

        Assert.Equal(new[] { 1, 2, 3, 4 }, _animator.Running.Order().ToArray());

        canvas.Keys[0].MotionIndex = (int)KeyMotionKind.Glow;   // an earlier key joins: the last of the four stops

        Assert.Equal(new[] { 0, 1, 2, 3 }, _animator.Running.Order().ToArray());
    }

    [AvaloniaFact]
    public void TheAnimation_ComesBackWithTheProfile()
    {
        var canvas = Create();
        canvas.Keys[0].MotionIndex = (int)KeyMotionKind.Shine;
        canvas.AddNewPage();   // saves the page being left
        Assert.Empty(_animator.Running);

        var other = Create();

        Assert.Equal((int)KeyMotionKind.Shine, other.Keys[0].MotionIndex);
        Assert.Contains(0, _animator.Running);
    }
}
