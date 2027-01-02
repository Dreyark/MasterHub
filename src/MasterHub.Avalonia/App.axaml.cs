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

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        ConfigureServices(services);
        if (TestCopy.IsOn) ConfigureTestCopy(services);
        Services = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = Services.GetRequiredService<MainWindow>();
            desktop.MainWindow = mainWindow;
            desktop.ShutdownRequested += (s, e) => ShutdownHardware();
            desktop.Exit += (s, e) => ShutdownHardware();
            var appSettings = Services.GetRequiredService<IProfileService>().GetAppSettings();
            if (!string.IsNullOrWhiteSpace(appSettings.LanguageCode))
                LocalizationService.Instance.SetLanguage(appSettings.LanguageCode);
            ConfigureWindowStartup(desktop, mainWindow, appSettings);
        }

        // Poza klasycznym desktopem (np. headless UI testy renderujące widoki do PNG) nie startujemy usług runtime
        // (host pluginów otwiera port i uruchamia procesy, auto-connect integracji, hook zamykania sprzętu).
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += (s, e) => ShutdownHardware();

        base.OnFrameworkInitializationCompleted();

        StartSmallServices();   // recently seen programs (T-01), the banner after a crash (T-35)
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime files)
            StartOpenFileRequests(files);

        // T-08: a draft that a crash left behind, or the setup tour on a deck with nothing set up (never forced)
        try { Services.GetRequiredService<MasterHub.Avalonia.ViewModels.MainViewModel>().OfferStartupHelp(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        // Makra: wczytanie biblioteki i (tylko przy aktywnych przypisaniach) włączenie globalnych haków wejścia.
        try { Services.GetRequiredService<MasterHub.Core.Macros.IMacroService>().Start(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        _ = Services.GetRequiredService<IStreamDeckPluginHost>().StartAsync();
        // T-25: an app (or a Claude Code session) that waits for the user makes the edge light pulse orange
        try
        {
            var board = Services.GetRequiredService<MasterHub.Core.Status.IStatusBoard>();
            var lights = Services.GetRequiredService<MasterHub.Core.Devices.DeckStatusLightService>();
            board.Changed += () => lights.Attention = board.Count(MasterHub.Core.Status.AppState.Waiting) > 0;
        }
        catch { /* the edge light is optional */ }
        // T-19: a notification or a question on the dial makes the edge breathe in its colour
        try
        {
            var overlay = Services.GetRequiredService<MasterHub.Core.Overlay.IDeckOverlayService>();
            var lights = Services.GetRequiredService<MasterHub.Core.Devices.DeckStatusLightService>();
            overlay.Changed += () => lights.Notice = MasterHub.Core.Devices.StatusLightResolver.Notice(overlay.EdgeColorHex);
        }
        catch { /* the edge light is optional */ }
        try { Services.GetRequiredService<MasterHub.Core.Api.ILocalApiServer>().Start(); } catch { /* port range busy: the API is optional */ }
        // T-34 #5: one log line a minute with the outbound calls per host
        try { Services.GetRequiredService<MasterHub.Core.Diagnostics.OutboundCallCounter>().Start(MasterHub.Core.Diagnostics.AppLog.Write); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { Services.GetRequiredService<MasterHub.Core.Diagnostics.IDiagnosticsService>().Start(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }   // the deck's performance line

        var haSettings = Services.GetRequiredService<IProfileService>().GetHomeAssistantSettings();
        if (haSettings.AutoConnect && !string.IsNullOrWhiteSpace(haSettings.AccessToken))
            _ = Services.GetRequiredService<IHomeAssistantService>().ConnectAsync();
    }

    private static int s_isShuttingDown;

    public static void ShutdownHardware()
    {
        if (System.Threading.Interlocked.Exchange(ref s_isShuttingDown, 1) != 0) return;
        HardwareWatchdog.SignalCleanExit();
        var sp = Services;
        Services = null!;
        try { sp?.GetService<MasterHub.Core.Api.ILocalApiServer>()?.Stop(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<MasterHub.Core.Diagnostics.OutboundCallCounter>()?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<MasterHub.Core.Diagnostics.IDiagnosticsService>()?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<MasterHub.Core.Macros.IMacroService>()?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        // on the pool, so that nothing in it waits for this (blocked) thread, and never longer than five seconds (B-12)
        try { if (sp?.GetService<IStreamDeckPluginHost>() is { } plugins) System.Threading.Tasks.Task.Run(plugins.StopAsync).Wait(TimeSpan.FromSeconds(5)); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<CanvasViewModel>()?.SaveCurrentStateToActiveProfile(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<MasterHub.Core.Profiles.Auto.IAppUsageService>()?.Stop(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }   // T-37: writes what was counted
        try { sp?.GetService<MasterHub.Core.Profiles.Auto.IPressCounter>()?.Flush(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<MasterHub.Core.Apps.IRecentAppsService>()?.Flush(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        bool handBack = false;   // T-35 #5: the deck's own animation, or dark
        try
        {
            handBack = sp?.GetService<IProfileService>()?.GetAppSettings().HandDeckBackOnExit == true;
            if (sp?.GetService<IMasterHubManager>() is { } deck)
            {
                handBack |= deck.IsPaused;   // a paused deck was given away already: leave it as it is
                deck.HandBackOnExit = handBack;
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<IMasterHubDeviceService>()?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { sp?.GetService<IMasterHubManager>()?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { if (!handBack) MasterHubManager.ExtinguishAllHardware(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { (sp as IDisposable)?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }
}
