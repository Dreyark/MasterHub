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

/// <summary>The style of a key on the canvas: it is drawn at once, saved with the profile and shown in the inspector.</summary>
public sealed class KeyStyleUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_styleui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private CanvasViewModel Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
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
    public void TheStyle_IsDrawnAtOnce_AndComesBackWithTheProfile()
    {
        var canvas = Create();
        var key = canvas.Keys[0];
        key.AssignedAction = DeckActionType.MediaNext;
        byte[] plain = key.RenderedJpegBytes!;

        key.BackgroundStyleIndex = (int)KeyBackgroundStyle.Gradient;
        key.HasFrame = true;
        key.BadgeText = "LIVE";

        Assert.NotEqual(plain, key.RenderedJpegBytes);
        Assert.Equal("LIV", key.BadgeText);
        canvas.AddNewPage();   // saves the page being left
        Assert.False(canvas.Keys[0].HasKeyStyle);

        var other = Create().Keys[0];
        Assert.Equal((int)KeyBackgroundStyle.Gradient, other.BackgroundStyleIndex);
        Assert.True(other.HasFrame);
        Assert.Equal("LIV", other.BadgeText);
    }

    [AvaloniaFact]
    public void TheInspector_ShowsTheStyle()
    {
        var key = Create().Keys[0];
        key.AssignedAction = DeckActionType.MediaNext;
        key.HasFrame = true;
        key.BadgeText = "2";

        Shot.Render(new KeyStyleSettingsView { DataContext = key }, "inspector_keystyle", 340, 320);
    }

    [AvaloniaFact]
    public void AKey_AndAPage_CanBeSavedAsPictures()
    {
        Directory.CreateDirectory(_dir);
        var canvas = Create();
        string png = Path.Combine(_dir, "key.png"), pack = Path.Combine(_dir, "page.streamDeckIconPack");
        Assert.False(canvas.SaveViewAsIconPack(pack));   // nothing on the page yet
        Assert.False(File.Exists(pack));

        canvas.Keys[0].AssignedAction = DeckActionType.MediaNext;
        canvas.Keys[0].CustomTitle = "Next\nsong";
        canvas.Keys[4].AssignedAction = DeckActionType.MediaStop;

        Assert.True(canvas.SaveKeyPicture(canvas.Keys[0], png));
        using (var picture = SkiaSharp.SKBitmap.Decode(png)) Assert.Equal((72, 72), (picture.Width, picture.Height));
        Assert.True(canvas.SaveViewAsIconPack(pack));
        Assert.Contains(canvas.Notices.Current, n => n.Text.Contains("page.streamDeckIconPack"));

        var icons = new MasterHub.Core.Rendering.Icons.IconPackStore(Path.Combine(_dir, "packs")).Import(pack).Icons;
        Assert.Equal(new[] { "Next song", "STOP" }, icons.Select(i => i.Name).ToArray());

        Assert.False(canvas.SaveKeyPicture(canvas.Keys[0], Path.Combine(_dir, "no", "such", "folder.png")));
        Assert.Contains(canvas.Notices.Current, n => n.Level == NoticeLevel.Error);
    }
}
