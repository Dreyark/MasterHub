using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Devices;
using MasterHub.Core.Integrations.Discord; using MasterHub.Core.Integrations.HomeAssistant; using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Streamlabs; using MasterHub.Core.Integrations.StreamDeck; using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Integrations.Kick; using MasterHub.Core.Integrations.JetKvm; using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Vlc; using MasterHub.Core.Integrations.Voicemod; using MasterHub.Core.Integrations.Twitch; using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.Localization;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Avalonia.ViewModels.Inspector;

namespace MasterHub.Avalonia;

/// <summary>Rejestracja usług DI aplikacji (wydzielone z App.axaml.cs - limit 150 linii dla plików widoków).</summary>
public partial class App
{
    internal static void ConfigureServices(IServiceCollection services)
    {
        // Core hardware & audio/system services
        services.AddSingleton<IMasterHubManager, MasterHubManager>();
        services.AddSingleton<IAudioService, WindowsAudioService>();
        services.AddSingleton<IAudioDeviceService, WindowsAudioDeviceService>();
        services.AddSingleton<MasterHub.Core.Profiles.Packages.IMediaStore>(_ => new MasterHub.Core.Profiles.Packages.MediaStore());
        services.AddSingleton<MasterHub.Core.Profiles.Packages.ProfilePackageService>();
        services.AddSingleton<MasterHub.Core.Profiles.Templates.IProfileTemplateService, MasterHub.Core.Profiles.Templates.ProfileTemplateService>();
        services.AddSingleton(sp => new MasterHub.Core.LiveValues.LiveTokenStore(sp.GetRequiredService<ISecretProtectionService>()));
        services.AddSingleton<MasterHub.Core.LiveValues.ILiveValueService>(sp => new MasterHub.Core.LiveValues.LiveValueService(
            sp.GetRequiredService<MasterHub.Core.LiveValues.LiveTokenStore>(), null,
            entityId => sp.GetService<IHomeAssistantService>()?.GetEntity(entityId)?.State,
            mouseBattery: () => sp.GetRequiredService<IRazerService>().ReadBattery(),
            audience: (source, channel, ct) => source switch
            {
                MasterHub.Core.LiveValues.LiveValueSourceKind.TwitchViewers => sp.GetRequiredService<ITwitchService>().GetAudienceAsync(channel, ct),
                MasterHub.Core.LiveValues.LiveValueSourceKind.KickViewers => sp.GetRequiredService<IKickService>().GetAudienceAsync(channel, ct),
                _ => sp.GetRequiredService<IYouTubeService>().GetAudienceAsync(channel, ct)
            },
            obs: new ObsStatReader(sp.GetRequiredService<IObsService>()).ReadAsync,
            computer: new PcStatReader(sp.GetRequiredService<ISystemMonitorService>()).ReadAsync));
        services.AddSingleton<ISystemControlService, WindowsSystemControlService>();
        services.AddSingleton<IStartupService, WindowsStartupService>();
        services.AddSingleton<ISecretProtectionService, SecretProtectionService>();
        services.AddSingleton<IProfileService>(sp => new ProfileService(null, sp.GetRequiredService<ISecretProtectionService>(),
            appVersion: typeof(App).Assembly.GetName().Version));
        services.AddSingleton<ISmartProfileService, SmartProfileService>();
        services.AddSingleton<ISystemMonitorService, SystemMonitorService>();
        services.AddSingleton<INowPlayingService, NowPlayingService>();
        services.AddSingleton<IAlbumCoverColorService>(_ => new AlbumCoverColorService());
        // Core integrations
        services.AddSingleton<IObsService, ObsService>();
        services.AddSingleton<IDiscordService>(_ => new DiscordService());
        services.AddSingleton<ITeamsService>(_ => new TeamsService());
        services.AddSingleton(_ => new TwitchDeviceAuth(new System.Net.Http.HttpClient()));
        services.AddSingleton<ITwitchTokenSource>(sp => new TwitchTokenSource(
            sp.GetRequiredService<IProfileService>(), sp.GetRequiredService<TwitchDeviceAuth>(), new System.Net.Http.HttpClient()));
        services.AddSingleton<ITwitchService>(sp =>
        {
            var tokens = sp.GetRequiredService<ITwitchTokenSource>();
            return new TwitchService(new System.Net.Http.HttpClient(new TwitchTokenHandler(tokens, new System.Net.Http.HttpClientHandler())), tokens);
        });
        services.AddSingleton(_ => new KickSignIn(new System.Net.Http.HttpClient()));
        services.AddSingleton<IKickTokenSource>(sp => new KickTokenSource(sp.GetRequiredService<IProfileService>(), sp.GetRequiredService<KickSignIn>()));
        services.AddSingleton<IKickService>(sp => new KickService(sp.GetRequiredService<IKickTokenSource>()));
        services.AddSingleton<IJetKvmService>(_ => new JetKvmService());
        services.AddSingleton<ISpotifyService, SpotifyService>();
        services.AddSingleton<IVlcService, VlcService>();
        services.AddSingleton<IVoicemodService, VoicemodService>();
        services.AddSingleton<IHomeAssistantService, HomeAssistantService>();
        services.AddSingleton<IYouTubeService>(sp =>
        {
            var settings = sp.GetRequiredService<IProfileService>().GetYouTubeSettings();
            var youTube = new YouTubeService();
            youTube.Configure(settings.Channel, settings.ApiKey);
            return youTube;
        });
        services.AddSingleton<IStreamlabsService>(_ => new StreamlabsService());
        services.AddSingleton<MasterHub.Core.Integrations.INameLists, MasterHub.Core.Integrations.NameLists>();
        services.AddSingleton<IRazerService, RazerService>();
        services.AddSingleton<IWootingService, WootingService>();
        services.AddSingleton<MasterHub.Core.Macros.IMacroService, MasterHub.Core.Macros.MacroService>();
        services.AddSingleton<IStreamDeckPluginHost, StreamDeckPluginHost>();
        services.AddSingleton<IPluginCatalogService, PluginCatalogService>();

        // Core actions & rendering & localization
        services.AddSingleton<ILocalizationService>(_ => LocalizationService.Instance);
        services.AddSingleton<IKeyInteractionEngine, KeyInteractionEngine>();
        services.AddSingleton(sp => new MasterHub.Core.Devices.DeckStatusLightService(
            sp.GetRequiredService<IObsService>(), sp.GetRequiredService<IDiscordService>(), sp.GetRequiredService<IAudioService>(),
            () => sp.GetRequiredService<IProfileService>().GetAppSettings().StatusLights));
        // T-25: what connected apps (and Claude Code sessions) report; keys and the edge light read it
        services.AddSingleton<MasterHub.Core.Status.IStatusBoard>(_ => new MasterHub.Core.Status.StatusBoard());
        services.AddSingleton<MasterHub.Core.Status.IAgentTracker>(sp => new MasterHub.Core.Status.AgentTracker(sp.GetRequiredService<MasterHub.Core.Status.IStatusBoard>()));
        services.AddSingleton<MasterHub.Core.Dialogs.IConfirmDialogService, MasterHub.Core.Dialogs.ConfirmDialogService>();
        services.AddSingleton<MasterHub.Core.Notices.INoticeCenter>(MasterHub.Core.Notices.NoticeCenter.Shared);   // T-34 #8 banners
        services.AddSingleton<MasterHub.Core.SystemControl.IElevationProbe, MasterHub.Core.SystemControl.WindowsElevationProbe>();
        services.AddSingleton<MasterHub.Core.Diagnostics.OutboundCallCounter>();   // T-34 #5
        services.AddSingleton<IKeyRenderer>(sp => new KeyRenderer(sp.GetRequiredService<IMasterHubManager>()));
        services.AddSingleton<IAnimatedKeyRenderer>(sp => new AnimatedKeyRenderer(sp.GetRequiredService<IKeyRenderer>()));
        services.AddSingleton<IAppIconExtractorService, AppIconExtractorService>();
        services.AddSingleton<MasterHub.Core.Apps.IInstalledAppsService>(_ => new MasterHub.Core.Apps.InstalledAppsService());

        // Assistant (T-37): profiles that prepare themselves, suggestions, counting. All of it is off until the user says yes.
        services.AddSingleton<MasterHub.Core.Profiles.Auto.IAssistSettingsStore>(sp =>
            new MasterHub.Core.Profiles.Auto.AssistSettingsStore(sp.GetRequiredService<IProfileService>()));
        services.AddSingleton<MasterHub.Core.Profiles.Auto.IAppUsageService>(_ => new MasterHub.Core.Profiles.Auto.AppUsageService());
        services.AddSingleton<MasterHub.Core.Apps.IRecentAppsService>(_ => new MasterHub.Core.Apps.RecentAppsService());
        services.AddSingleton<MasterHub.Core.Profiles.Auto.IPressCounter>(sp =>
        {
            var store = sp.GetRequiredService<MasterHub.Core.Profiles.Auto.IAssistSettingsStore>();
            return new MasterHub.Core.Profiles.Auto.PressCounter(() => store.PressCountingOn);
        });
        services.AddSingleton<MasterHub.Core.Profiles.Auto.IAutoProfileService>(sp => new MasterHub.Core.Profiles.Auto.AutoProfileService(
            sp.GetRequiredService<IProfileService>(), sp.GetRequiredService<MasterHub.Core.Profiles.Templates.IProfileTemplateService>(),
            sp.GetRequiredService<MasterHub.Core.Apps.IInstalledAppsService>(), sp.GetRequiredService<MasterHub.Core.Profiles.Auto.IAssistSettingsStore>(),
            () => LocalizationService.Instance.CurrentLanguageCode ?? "en"));
        services.AddSingleton<MasterHub.Core.Profiles.Auto.INudgeService>(sp => new MasterHub.Core.Profiles.Auto.NudgeService(
            sp.GetRequiredService<IProfileService>(), sp.GetRequiredService<MasterHub.Core.Profiles.Auto.IAssistSettingsStore>(),
            sp.GetRequiredService<MasterHub.Core.Profiles.Auto.IAppUsageService>(), sp.GetRequiredService<MasterHub.Core.Profiles.Auto.IPressCounter>(),
            sp.GetRequiredService<MasterHub.Core.Apps.IInstalledAppsService>()));

        services.AddSingleton<MasterHub.Core.Updates.IUpdateService>(sp => new MasterHub.Core.Updates.UpdateService(sp.GetRequiredService<IProfileService>()));

        // Avalonia Presentation Services
        // T-19: the dial layers sit between the app and the deck
        services.AddSingleton<MasterHub.Core.Overlay.IDeckOverlayService>(_ => new MasterHub.Core.Overlay.DeckOverlayService());
        services.AddSingleton<IMasterHubDeviceService>(sp =>
        {
            var manager = sp.GetRequiredService<IMasterHubManager>();
            // before the modules are opened: how their pictures are sent (P-07)
            if (manager is MasterHub.Core.Diagnostics.IDiagnosticsHardware pictures)
                pictures.OverlapPictures = sp.GetRequiredService<IProfileService>().GetAppSettings().OverlapPictures;
            return new OverlayDeviceService(new MasterHubDeviceService(manager), sp.GetRequiredService<MasterHub.Core.Overlay.IDeckOverlayService>());
        });
        services.AddSingleton<MasterHub.Core.Timers.ITimerService>(_ => new MasterHub.Core.Timers.TimerService());
        services.AddSingleton<MasterHub.Core.Audio.ISoundboardService>(sp => new MasterHub.Core.Audio.SoundboardService(
            new MasterHub.Core.Audio.NAudioSoundOutputFactory(), sp.GetService<IAudioDeviceService>()));
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<ITrayService, TrayService>();

        // ViewModels
        services.AddSingleton<NavigationViewModel>();
        services.AddSingleton<CanvasViewModel>();
        services.AddSingleton<DeviceHeaderViewModel>();
        services.AddSingleton<ActionLibraryViewModel>();
        services.AddSingleton<InspectorViewModel>();
        services.AddSingleton<MasterHub.Avalonia.ViewModels.Pages.ProfilesPageViewModel>();
        // Lokalne API (loopback HTTP + token) dla CLI / skryptów / MCP – start w App, stop przy zamykaniu.
        services.AddSingleton<MasterHub.Core.Api.ILocalApiServer>(sp => new MasterHub.Core.Api.LocalApiServer(
            sp.GetRequiredService<IProfileService>(), sp.GetRequiredService<ISecretProtectionService>(),
            sp.GetRequiredService<IMasterHubManager>(), sp.GetRequiredService<ISmartProfileService>())
        {
            Apps = sp.GetRequiredService<MasterHub.Core.Apps.IInstalledAppsService>(),
            Status = sp.GetRequiredService<MasterHub.Core.Status.IStatusBoard>(),
            Agents = sp.GetRequiredService<MasterHub.Core.Status.IAgentTracker>(),
            Overlay = sp.GetRequiredService<MasterHub.Core.Overlay.IDeckOverlayService>(),
            VirtualDeck = sp.GetRequiredService<IMasterHubManager>() as MasterHub.Core.Devices.Virtual.IVirtualDeck,
            Host = new MasterHub.Avalonia.Services.LocalApiHost(
                sp.GetRequiredService<MasterHub.Avalonia.ViewModels.Pages.ProfilesPageViewModel>(),
                sp.GetRequiredService<CanvasViewModel>(), sp.GetRequiredService<IProfileService>())
        });
        services.AddSingleton<MasterHub.Avalonia.ViewModels.Pages.ActionStorePageViewModel>();
        services.AddSingleton<MasterHub.Avalonia.ViewModels.Pages.MacrosPageViewModel>();
        services.AddSingleton<MasterHub.Avalonia.ViewModels.Pages.LogsPageViewModel>();
        // T-29: module test, self-checks, hardware journal and the problem report
        services.AddSingleton<MasterHub.Core.Diagnostics.IDiagnosticsService>(sp => new MasterHub.Core.Diagnostics.DiagnosticsService(
            sp.GetRequiredService<IMasterHubManager>(),
            new MasterHub.Core.Diagnostics.SystemProbe(sp.GetRequiredService<ISecretProtectionService>(), sp.GetRequiredService<IStartupService>(),
                sp.GetRequiredService<IMasterHubManager>() is MasterHub.Core.Devices.Virtual.IVirtualDeck deck ? () => deck.Modules.Count(m => m.Attached) : null)));
        services.AddSingleton(sp => new MasterHub.Avalonia.ViewModels.Pages.DiagnosticsPageViewModel(
            sp.GetRequiredService<MasterHub.Core.Diagnostics.IDiagnosticsService>(), () => DiagnosticsContext.Build(
                sp.GetRequiredService<IProfileService>(), sp.GetRequiredService<IStreamDeckPluginHost>()),
            profiles: sp.GetRequiredService<IProfileService>()));
        services.AddSingleton<MasterHub.Avalonia.ViewModels.Pages.SettingsPageViewModel>();
        services.AddSingleton<MainViewModel>();

        // Views
        services.AddTransient<MainWindow>();
    }
}
