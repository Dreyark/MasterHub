using System.Reflection;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.StreamDeck;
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

/// <summary>A stand-in for any service that remembers its calls, answers with set values and can raise its events.</summary>
public class LiveProxy<T> : DispatchProxy where T : class
{
    private readonly Dictionary<string, Delegate?> _handlers = new();

    public List<(string Name, object?[] Args)> Calls { get; } = new();
    public Dictionary<string, object?> Values { get; } = new();

    public static (T Service, LiveProxy<T> Log) Create()
    {
        var service = Create<T, LiveProxy<T>>();
        return (service, (LiveProxy<T>)(object)service);
    }

    protected override object? Invoke(MethodInfo? m, object?[]? args)
    {
        string name = m!.Name;
        if (name.StartsWith("add_")) { _handlers[name[4..]] = Delegate.Combine(_handlers.GetValueOrDefault(name[4..]), (Delegate)args![0]!); return null; }
        if (name.StartsWith("remove_")) { _handlers[name[7..]] = Delegate.Remove(_handlers.GetValueOrDefault(name[7..]), (Delegate)args![0]!); return null; }

        lock (Calls) Calls.Add((name, args ?? Array.Empty<object?>()));
        if (Values.TryGetValue(name.StartsWith("get_") ? name[4..] : name, out var value)) return value;
        return EmptyValue(m.ReturnType);
    }

    private static object? EmptyValue(Type t)
    {
        if (t == typeof(void)) return null;
        if (t == typeof(Task)) return Task.CompletedTask;
        if (t == typeof(string)) return "";
        if (t.IsArray) return Array.CreateInstance(t.GetElementType()!, 0);
        if (t.IsGenericType)
        {
            var def = t.GetGenericTypeDefinition();
            var arg = t.GetGenericArguments()[0];
            if (def == typeof(IReadOnlyList<>) || def == typeof(IEnumerable<>) || def == typeof(IReadOnlyCollection<>)) return Array.CreateInstance(arg, 0);
            if (def == typeof(Task<>)) return typeof(Task).GetMethod("FromResult")!.MakeGenericMethod(arg).Invoke(null, new[] { EmptyValue(arg) });
        }
        return t.IsValueType ? Activator.CreateInstance(t) : null;
    }

    public void Raise(string eventName, params object?[] args) => _handlers.GetValueOrDefault(eventName)?.DynamicInvoke(args);

    /// <summary>The calls of the named methods in order, as <c>Name(arg, arg)</c>.</summary>
    public List<string> Log(params string[] names)
    {
        lock (Calls) return Calls.Where(c => names.Contains(c.Name)).Select(c => $"{c.Name}({string.Join(", ", c.Args.Where(a => a is not CancellationToken))})").ToList();
    }

    public void Clear() { lock (Calls) Calls.Clear(); }
}

/// <summary>The canvas with real profiles on a made-up deck whose keys can be pressed; every service only remembers what it was asked.</summary>
public sealed class DeckRig : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_rig_" + Guid.NewGuid().ToString("N"));

    public CanvasViewModel Canvas { get; }
    public ProfileService Profiles { get; }
    public LiveProxy<IMasterHubDeviceService> Deck { get; }
    public LiveProxy<ISystemControlService> System { get; }
    public LiveProxy<IAudioService> Audio { get; }
    public LiveProxy<IDiscordService> Discord { get; }
    public LiveProxy<IObsService> Obs { get; }
    public LiveProxy<ITwitchService> Twitch { get; }
    public LiveProxy<IKickService> Kick { get; }
    public LiveProxy<IJetKvmService> Kvm { get; }
    public LiveProxy<ISpotifyService> Spotify { get; }
    public LiveProxy<IStreamDeckPluginHost> Plugins { get; }
    public LiveProxy<ISystemMonitorService> Monitor { get; }
    public LiveProxy<IRazerService> Razer { get; }
    public LiveProxy<IWootingService> Wooting { get; }
    public LiveProxy<IAlbumCoverColorService> Cover { get; }
    public LiveProxy<MasterHub.Core.Integrations.HomeAssistant.IHomeAssistantService> Home { get; }

    public DeckRig(IKeyInteractionEngine? engine = null, MasterHub.Core.Timers.ITimerService? timers = null,
        MasterHub.Core.LiveValues.ILiveValueService? liveValues = null, MasterHub.Core.Devices.IMasterHubManager? driver = null,
        MasterHub.Core.Audio.IAudioDeviceService? audioDevices = null, MasterHub.Core.Dialogs.IConfirmDialogService? confirm = null)
    {
        static T F<T>() where T : class => EmptyProxy<T>.Create();
        Profiles = new ProfileService(_dir, new SecretProtectionService());
        var obsSettings = Profiles.GetObsSettings();
        obsSettings.AutoConnect = false;   // otherwise the app connects by itself when OBS happens to run on this PC
        Profiles.SaveObsSettings(obsSettings);
        (var deck, Deck) = LiveProxy<IMasterHubDeviceService>.Create();
        (var system, System) = LiveProxy<ISystemControlService>.Create();
        (var audio, Audio) = LiveProxy<IAudioService>.Create();
        (var discord, Discord) = LiveProxy<IDiscordService>.Create();
        (var obs, Obs) = LiveProxy<IObsService>.Create();
        (var twitch, Twitch) = LiveProxy<ITwitchService>.Create();
        (var kick, Kick) = LiveProxy<IKickService>.Create();
        (var kvm, Kvm) = LiveProxy<IJetKvmService>.Create();
        (var spotify, Spotify) = LiveProxy<ISpotifyService>.Create();
        (var plugins, Plugins) = LiveProxy<IStreamDeckPluginHost>.Create();
        (var monitor, Monitor) = LiveProxy<ISystemMonitorService>.Create();
        (var razer, Razer) = LiveProxy<IRazerService>.Create();
        (var wooting, Wooting) = LiveProxy<IWootingService>.Create();
        (var cover, Cover) = LiveProxy<IAlbumCoverColorService>.Create();
        (var home, Home) = LiveProxy<MasterHub.Core.Integrations.HomeAssistant.IHomeAssistantService>.Create();
        Spotify.Values["CurrentState"] = new SpotifyPlaybackState(false, false, SpotifyRepeatMode.Off, false, null, null, null, null, null, 0, false);

        // with a driver the canvas works on it the way it does in the app, instead of on a made-up deck
        if (driver != null) deck = new MasterHubDeviceService(driver);
        IKeyRenderer keys = driver == null ? F<IKeyRenderer>() : new KeyRenderer(driver);
        Canvas = new CanvasViewModel(deck, keys, driver == null ? F<IAnimatedKeyRenderer>() : new AnimatedKeyRenderer(keys), system,
            audio, razer, wooting, monitor, F<INowPlayingService>(),
            obs, discord, F<ITeamsService>(), twitch, kick, kvm,
            spotify, F<IVlcService>(), F<IVoicemodService>(), F<IStreamlabsService>(), Profiles,
            homeAssistantService: home, keyInteractionEngine: engine, streamDeckPluginHost: plugins, timers: timers, albumCover: cover, liveValues: liveValues, audioDevices: audioDevices, confirmDialog: confirm)
        {
            SuppressAudioOnStartup = false,
            Notices = new NoticeCenter()
        };
        Canvas.ApplyProfile(Profiles.GetActiveProfile());
        Pump();
    }

    public void Dispose()
    {
        Pump();   // what is still waiting for the UI thread must not run after the folder is gone
        try { Directory.Delete(_dir, true); } catch { }
    }

    public static void Pump() => global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    /// <summary>Pumps until <paramref name="done"/>; the results of service calls come from the thread pool.</summary>
    public static bool PumpUntil(Func<bool> done)
    {
        for (int i = 0; i < 200; i++)
        {
            Pump();
            if (done()) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    public void Down(int key) { Deck.Raise("KeyStateChanged", key, true); Pump(); }

    public void Up(int key) { Deck.Raise("KeyStateChanged", key, false); Pump(); }

    /// <summary>A saved profile with the given pages; each page is its keys from the first one on.</summary>
    public ProfileModel Save(string name, params KeyAssignmentModel[][] pages)
    {
        var profile = Profiles.CreateProfile(name, setAsActive: false);
        profile.Pages = pages.Select((keys, i) => new KeyPageModel
        {
            PageIndex = i,
            Name = $"{name} {i + 1}",
            Keys = Enumerable.Range(0, 15).Select(k => k < keys.Length ? With(keys[k], k) : new KeyAssignmentModel { Index = k }).ToList()
        }).ToList();
        profile.Keys = profile.Pages[0].Keys.ToList();
        Profiles.SaveProfile(profile);
        return profile;
    }

    private static KeyAssignmentModel With(KeyAssignmentModel key, int index) { key.Index = index; return key; }

    /// <summary>What the app does when the user picks a profile.</summary>
    public void Pick(ProfileModel profile)
    {
        Profiles.SetActiveProfile(profile.Id);
        Canvas.SwitchToProfile(profile);
        Pump();
    }

    public KeyItemViewModel Key(int index) => Canvas.Keys[index];
}
