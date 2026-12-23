using System.Reflection;
using System.Runtime.InteropServices;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Vlc;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;

namespace MasterHub.Core.Tests;

/// <summary>A shortcut meant for one program never lands in another one, and says so when it could not be sent.</summary>
public class WindowInputTests
{
    /// <summary>A desktop of numbers: no real window is touched.</summary>
    private sealed class Desktop : WindowInput
    {
        public nint Front = 1;
        public bool Refuses;
        public nint StolenBy;
        public List<nint> SentTo { get; } = new();

        protected override nint Foreground() => Front;
        protected override void BringToFront(nint window) { if (!Refuses) Front = StolenBy != 0 ? StolenBy : window; }
        public Task<bool> Send(nint window) => SendAsync(window, () => SentTo.Add(Front));
    }

    [Fact]
    public async Task TheWindowGetsTheKeys_AndTheFocusGoesBack()
    {
        var desktop = new Desktop();

        Assert.True(await desktop.Send(7));

        Assert.Equal(new nint[] { 7 }, desktop.SentTo);
        Assert.Equal(1, desktop.Front);
    }

    [Fact]
    public async Task AWindowThatIsAlreadyInFront_StaysThere()
    {
        var desktop = new Desktop { Front = 7 };

        Assert.True(await desktop.Send(7));

        Assert.Equal(new nint[] { 7 }, desktop.SentTo);
        Assert.Equal(7, desktop.Front);
    }

    [Fact]
    public async Task WithoutTheWindow_NothingIsSent()
    {
        var desktop = new Desktop();
        Assert.False(await desktop.Send(0));
        Assert.Empty(desktop.SentTo);
    }

    [Fact]
    public async Task AWindowThatDoesNotComeToTheFront_GetsNothing_AndNeitherDoesTheOneInFront()
    {
        var desktop = new Desktop { Refuses = true };
        Assert.False(await desktop.Send(7));
        Assert.Empty(desktop.SentTo);
    }

    [Fact]
    public async Task AnotherWindowThatCameToTheFrontMeanwhile_GetsNothing_AndKeepsTheFocus()
    {
        var desktop = new Desktop { StolenBy = 9 };
        Assert.False(await desktop.Send(7));
        Assert.Empty(desktop.SentTo);
        Assert.Equal(9, desktop.Front);
    }

    [Fact]
    public async Task ClosingAProgramThatHangs_DoesNotWaitForIt()
    {
        using var ready = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        IntPtr window = IntPtr.Zero;
        var hung = new Thread(() =>
        {
            window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3) /* message-only: never on screen */, 0, 0, 0);
            ready.Set();
            done.Wait();   // never reads its messages
            DestroyWindow(window);
        }) { IsBackground = true };
        hung.Start();
        ready.Wait();
        Assert.NotEqual(IntPtr.Zero, window);

        var closing = Task.Run(() => WindowsSystemControlService.RequestClose(window));
        bool returned = await Task.WhenAny(closing, Task.Delay(3000)) == closing;
        done.Set();
        hung.Join();

        Assert.True(returned, "closing waited for the window that hangs");
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
}

/// <summary>What the players and Voicemod answer when the program is not there: a failure, never a state that nobody set.</summary>
public sealed class DesktopFallbackTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_fallback_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>Records every call; nothing reaches Windows.</summary>
    public class RecordingSystem : DispatchProxy
    {
        public List<string> Calls { get; } = new();
        public bool WindowFound;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Add(method!.Name + "(" + string.Join(", ", (args ?? Array.Empty<object?>()).Where(a => a is string)) + ")");
            if (method.ReturnType == typeof(Task<bool>)) return Task.FromResult(WindowFound);
            return method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }

    private (ProfileService Profiles, ISystemControlService System, RecordingSystem Record) Machine(bool windowFound)
    {
        var system = DispatchProxy.Create<ISystemControlService, RecordingSystem>();
        var record = (RecordingSystem)(object)system;
        record.WindowFound = windowFound;
        return (new ProfileService(_dir, new SecretProtectionService()), system, record);
    }

    private SpotifyService Spotify(ProfileService profiles, ISystemControlService system)
    {
        var spotify = new SpotifyService(profiles, system);
        spotify.Configure(new SpotifySettingsModel { AutoConnect = false, FallbackToDesktopHotkeys = true });
        return spotify;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SpotifyWithoutASignIn_ChangesItsStateOnlyWhenTheShortcutWasSent(bool windowFound)
    {
        var (profiles, system, record) = Machine(windowFound);
        using var spotify = Spotify(profiles, system);

        Assert.Equal(windowFound, await spotify.ToggleShuffleAsync());
        Assert.Equal(windowFound, spotify.IsShuffle);
        Assert.Equal(windowFound ? SpotifyRepeatMode.Context : SpotifyRepeatMode.Off, await spotify.ToggleRepeatAsync());
        Assert.Equal(new[] { "SendHotkeyToAppAsync(Spotify, Ctrl+S)", "SendHotkeyToAppAsync(Spotify, Ctrl+R)" }, record.Calls);
    }

    [Theory]
    [InlineData("spotify:playlist:37i9dQ", "LaunchProcess(spotify:playlist:37i9dQ)")]
    [InlineData("https://open.spotify.com/playlist/37i9dQ?si=x", "LaunchProcess(spotify:playlist:37i9dQ)")]
    public async Task PlayingAnAddressWithoutASignIn_OpensTheSpotifyProgram(string address, string expected)
    {
        var (profiles, system, record) = Machine(false);
        using var spotify = Spotify(profiles, system);

        Assert.True(await spotify.PlayUriAsync(address));

        Assert.Equal(expected, Assert.Single(record.Calls));
    }

    [Fact]
    public async Task PlayingSomethingThatIsNoAddress_IsNeverRunAsAProgram()
    {
        var (profiles, system, record) = Machine(false);
        using var spotify = Spotify(profiles, system);

        await spotify.PlayUriAsync(@"C:\Windows\System32\calc.exe");

        Assert.DoesNotContain(record.Calls, c => c.Contains("calc.exe") && !c.Contains("spotify:"));
    }

    [Fact]
    public async Task VlcThatIsNotRunning_IsNotFullscreen()
    {
        var (profiles, system, record) = Machine(false);
        using var vlc = new VlcService(profiles, system);
        vlc.Configure(new VlcSettingsModel { Host = "127.0.0.1", Port = 1, AutoConnect = false, FallbackToDesktopHotkeys = true });

        Assert.False(await vlc.ToggleFullscreenAsync());

        Assert.False(vlc.IsFullscreen);
        Assert.Equal("SendHotkeyToAppAsync(vlc, F)", Assert.Single(record.Calls));
    }

    [Fact]
    public async Task VoicemodThatIsNotConnected_ChangesNothing()
    {
        var (_, system, _) = Machine(false);
        using var voicemod = new VoicemodService(new ProfileService(_dir, new SecretProtectionService()), system);
        int events = 0;
        voicemod.StateChanged += _ => events++;

        Assert.False(await voicemod.ToggleVoiceChangerAsync());
        Assert.False(await voicemod.ToggleHearMyVoiceAsync());
        Assert.False(await voicemod.ToggleBackgroundEffectsAsync());
        Assert.False(await voicemod.SetBackgroundEffectsAsync(true));
        Assert.False(await voicemod.ToggleMuteMicAsync());   // no microphone service here

        Assert.False(voicemod.IsVoiceChangerEnabled || voicemod.IsHearMyVoiceEnabled || voicemod.IsMicMuted);
        Assert.Equal(0, events);
    }
}
