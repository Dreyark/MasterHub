using Avalonia.Headless.XUnit;
using Avalonia.Media;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Avalonia.ViewModels.Inspector;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Devices;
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

/// <summary>The look a profile gives to new keys, and the warning about text that cannot be read.</summary>
public sealed class NewKeyLookUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_newlook_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private (CanvasViewModel Canvas, InspectorViewModel Inspector, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var device = F<IMasterHubDeviceService>();
        var canvas = new CanvasViewModel(device, F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IStreamlabsService>(), profiles)
        {
            Notices = new NoticeCenter()
        };
        canvas.ApplyProfile(profiles.GetActiveProfile(), saveCurrent: false);
        var inspector = new InspectorViewModel(new DeviceHeaderViewModel(device), new ActionLibraryViewModel(), canvas);
        return (canvas, inspector, profiles);
    }

    private static void Pick(CanvasViewModel canvas, InspectorViewModel inspector, int key, DeckActionType action)
    {
        canvas.SelectKeyCommand.Execute(canvas.Keys[key]);
        inspector.ActionLibrary.ChooseAction(new ActionCatalogItem("Picked", "Test", "▶", ManipulatorType.Key, KeyAction: action));
    }

    [AvaloniaFact]
    public void ANewKey_TakesTheLook_AnExistingOrColouredOneKeepsItsOwn()
    {
        var (canvas, inspector, profiles) = Create();
        using var _ = canvas;
        Pick(canvas, inspector, 0, DeckActionType.MediaNext);
        var model = canvas.Keys[0];
        model.BackgroundColorHex = "#102A43";
        model.TextColorHex = "#FFE08A";
        model.BackgroundStyleIndex = (int)KeyBackgroundStyle.Gradient;
        model.PatternIndex = (int)KeyPatternKind.Dots;
        model.EffectIndex = (int)KeyEffectKind.Film;
        model.HasFrame = true;
        model.TitleIsItalic = true;
        model.BadgeText = "1";

        Assert.False(model.HasNewKeyLook);
        model.UseLookForNewKeysCommand.Execute(null);
        Assert.True(model.HasNewKeyLook);

        canvas.Keys[2].BackgroundColorHex = "#400000";          // coloured before it got an action
        Pick(canvas, inspector, 1, DeckActionType.MediaPrevious);
        Pick(canvas, inspector, 2, DeckActionType.MediaPlayPause);

        var fresh = canvas.Keys[1];
        Assert.Equal("#102A43", fresh.BackgroundColorHex);
        Assert.Equal("#FFE08A", fresh.TextColorHex);
        Assert.Equal((int)KeyBackgroundStyle.Gradient, fresh.BackgroundStyleIndex);
        Assert.Equal((int)KeyPatternKind.Dots, fresh.PatternIndex);
        Assert.Equal((int)KeyEffectKind.Film, fresh.EffectIndex);
        Assert.True(fresh.HasFrame);
        Assert.True(fresh.TitleIsItalic);
        Assert.False(fresh.HasBadge);                           // the badge belongs to one key
        Assert.Equal("#400000", canvas.Keys[2].BackgroundColorHex);

        // picking another action for a key that has one leaves its look alone
        fresh.BackgroundColorHex = "#000000";
        Pick(canvas, inspector, 1, DeckActionType.MediaNext);
        Assert.Equal("#000000", fresh.BackgroundColorHex);

        // it is the profile's, so it survives a restart
        var saved = new ProfileService(_dir, new SecretProtectionService()).GetActiveProfile().NewKeyLook;
        Assert.Equal("#102A43", saved?.BackgroundColorHex);

        fresh.ForgetNewKeyLookCommand.Execute(null);
        Assert.Null(profiles.GetActiveProfile().NewKeyLook);
        Pick(canvas, inspector, 3, DeckActionType.MediaNext);
        Assert.Equal("#000000", canvas.Keys[3].BackgroundColorHex);
    }

    [AvaloniaFact]
    public void TextThatCannotBeRead_IsPointedOut()
    {
        var (canvas, inspector, _) = Create();
        using var disposed = canvas;
        Pick(canvas, inspector, 0, DeckActionType.MediaNext);
        var key = canvas.Keys[0];
        Assert.False(key.HasLowContrast);

        var raised = new List<string?>();
        key.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        key.BackgroundColor = Color.Parse("#E5E7EB");     // white text on a light key
        Assert.True(key.HasLowContrast);
        Assert.Contains(nameof(KeyItemViewModel.HasLowContrast), raised);

        Shot.Render(new KeyStyleSettingsView { DataContext = key }, "inspector_keystyle_contrast", 340, 380);

        key.BackgroundStyleIndex = (int)KeyBackgroundStyle.Outline;     // black inside the ring
        Assert.False(key.HasLowContrast);
    }
}
