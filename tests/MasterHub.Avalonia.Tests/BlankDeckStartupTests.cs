using System.Reflection;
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
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;
using SkiaSharp;

namespace MasterHub.UiTests;

/// <summary>
/// Starting with no saved profile: what the app really sends to the deck. Every LED is told to be off, the keys and the dial are drawn black,
/// and the backlight stays on (a backlight of 0 locks the module).
/// </summary>
public sealed class BlankDeckStartupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_blank_ui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    /// <summary>Remembers every call the app makes to the deck; answers like <see cref="EmptyProxy{T}"/>.</summary>
    public class RecordingDevice : DispatchProxy
    {
        public List<(string Name, object?[] Args)> Calls { get; } = new();

        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            Calls.Add((m!.Name, args ?? Array.Empty<object?>()));
            var t = m.ReturnType;
            if (t == typeof(void)) return null;
            if (t == typeof(Task)) return Task.CompletedTask;
            if (t == typeof(Task<bool>)) return Task.FromResult(true);
            if (t == typeof(string)) return "";
            if (t.IsArray) return Array.CreateInstance(t.GetElementType()!, 0);
            if (t.IsGenericType && t.GetGenericTypeDefinition() is var d && (d == typeof(IReadOnlyList<>) || d == typeof(IEnumerable<>) || d == typeof(IReadOnlyCollection<>)))
                return Array.CreateInstance(t.GetGenericArguments()[0], 0);
            return t.IsValueType ? Activator.CreateInstance(t) : null;
        }
    }

    private (CanvasViewModel Canvas, RecordingDevice Device, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var proxy = DispatchProxy.Create<IMasterHubDeviceService, RecordingDevice>();
        var canvas = new CanvasViewModel(proxy, F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IStreamlabsService>(), profiles);
        return (canvas, (RecordingDevice)(object)proxy, profiles);
    }

    private static bool IsBlack(byte[] jpeg)
    {
        using var bitmap = SKBitmap.Decode(jpeg);
        for (int y = 0; y < bitmap.Height; y += 2)
            for (int x = 0; x < bitmap.Width; x += 2)
            {
                var c = bitmap.GetPixel(x, y);
                if (Math.Max(c.Red, Math.Max(c.Green, c.Blue)) > 3) return false;
            }
        return true;
    }

    private static void AssertNothingBound(CanvasViewModel canvas)
    {
        Assert.All(canvas.Keys, k => Assert.Equal(DeckActionType.None, k.AssignedAction));
        Assert.All(canvas.Sliders, s => Assert.Equal(AudioTargetType.None, s.TargetType));
        Assert.All(canvas.Rollers, r => Assert.Equal(RollerActionType.None, r.AssignedAction));
        Assert.All(canvas.Knobs, k => Assert.Equal((RollerActionType.None, DeckActionType.None), (k.RotateAction, k.PressAction)));
        Assert.Equal((RollerActionType.None, DeckActionType.None), (canvas.Dial.RotateAction, canvas.Dial.PressAction));
    }

    [AvaloniaFact]
    public void OnTheFirstStart_NothingIsBound()
    {
        var (canvas, _, profiles) = Create();
        AssertNothingBound(canvas);                            // before any profile is on the deck

        canvas.ApplyProfile(profiles.GetActiveProfile());
        AssertNothingBound(canvas);
    }

    [AvaloniaFact]
    public void AProfileThatSaysNothingAboutAControl_BindsNothingToIt()
    {
        var (canvas, _, _) = Create();

        canvas.ApplyProfile(new ProfileModel { Id = "bare", Name = "Bare" });   // no faders, rollers or knobs listed

        AssertNothingBound(canvas);
    }

    [AvaloniaFact]
    public void SwitchingToAProfileThatSaysNothing_LeavesNothingOfTheOneBefore()
    {
        var (canvas, _, _) = Create();
        var bound = ProfileModel.CreateEmpty("Bound");
        bound.Sliders[0].TargetType = AudioTargetType.MasterPlayback;
        bound.Sliders[0].DisplayTarget = "🔊 Master volume";
        bound.Rollers[0].Action = RollerActionType.MasterVolume;
        bound.Knobs[0].RotateAction = RollerActionType.MasterVolume;
        bound.Knobs[0].PressAction = DeckActionType.MasterMute;
        bound.Dial.RotateAction = RollerActionType.MediaTrack;
        bound.Dial.PressAction = DeckActionType.MediaPlayPause;
        canvas.ApplyProfile(bound, saveCurrent: false);
        Assert.Equal(AudioTargetType.MasterPlayback, canvas.Sliders[0].TargetType);

        canvas.ApplyProfile(new ProfileModel { Id = "bare", Name = "Bare", Dial = null! }, saveCurrent: false);

        AssertNothingBound(canvas);
    }

    [AvaloniaFact]
    public void WithNoSavedProfile_EveryLedIsOff_AndTheLcdsAreBacklitBlack()
    {
        var (canvas, device, profiles) = Create();

        canvas.ApplyProfile(profiles.GetActiveProfile());      // nothing is saved: the app falls back to its dark default
        canvas.PushAllHardwareState();                         // what happens when the deck connects

        // no LED is ever told to show a colour or any brightness
        foreach (var call in device.Calls.Where(c => c.Name is "SetSliderLedColor" or "SetRollerLedColor" or "SetKnobLedColor"))
            Assert.True(call.Args.Skip(1).Cast<byte>().All(v => v == 0), $"{call.Name} was given a colour: {string.Join(",", call.Args)}");
        var baseColors = device.Calls.Where(c => c.Name == "SetBaseLedColor").ToList();
        Assert.NotEmpty(baseColors);
        Assert.All(baseColors, c => Assert.True(c.Args.Cast<byte>().All(v => v == 0), "the base edge light must be off"));
        Assert.All(device.Calls.Where(c => c.Name == "SetKnobLedBrightness"), c => Assert.Equal((byte)0, c.Args[1]));
        Assert.Equal(new[] { 0, 1, 2 }, device.Calls.Where(c => c.Name == "SetKnobLedColor").Select(c => Convert.ToInt32(c.Args[0])).Distinct().Order());
        Assert.Equal(5, device.Calls.Where(c => c.Name == "SetSliderLedColor").Select(c => Convert.ToInt32(c.Args[0])).Distinct().Count());
        Assert.DoesNotContain(device.Calls, c => c.Name is "SetBaseLedMode" or "SetSliderLedMode");   // no effect that could light something

        // the LCDs: backlight on (never 0), every key black, the dial black
        Assert.Equal((byte)100, device.Calls.Last(c => c.Name == "SetBrightness").Args[0]);
        var keyImages = device.Calls.Where(c => c.Name == "SetKeyImage").GroupBy(c => Convert.ToInt32(c.Args[0])).ToList();
        Assert.Equal(15, keyImages.Count);
        Assert.All(keyImages, g => Assert.True(IsBlack((byte[])g.Last().Args[1]!), $"key {g.Key} must be black"));

        Assert.Equal((byte)100, device.Calls.Last(c => c.Name == "SetDialBrightness").Args[0]);
        Assert.Equal(new object[] { (byte)0, (byte)0, (byte)0 }, device.Calls.Last(c => c.Name == "SetDialColor").Args);
    }
}
