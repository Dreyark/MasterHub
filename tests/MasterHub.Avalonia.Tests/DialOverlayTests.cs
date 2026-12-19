using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Avalonia.Views.Pages;
using MasterHub.Core.Devices;
using MasterHub.Core.Overlay;
using MasterHub.Core.Rendering;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>T-19: the layers between the app and the deck – what is held back, what comes back, and which presses a question takes.</summary>
public sealed class DialOverlayTests
{
    /// <summary>A deck that remembers what was drawn on it and can be pressed.</summary>
    public class PressableDevice : DispatchProxy
    {
        public List<(string Name, object?[] Args)> Calls { get; } = new();
        private readonly Dictionary<string, Delegate?> _handlers = new();
        public Dictionary<string, object> Values { get; } = new();

        protected override object? Invoke(MethodInfo? m, object?[]? args)
        {
            string name = m!.Name;
            if (name.StartsWith("add_")) { _handlers[name[4..]] = Delegate.Combine(_handlers.GetValueOrDefault(name[4..]), (Delegate)args![0]!); return null; }
            if (name.StartsWith("remove_")) return null;
            if (name.StartsWith("get_") && Values.TryGetValue(name[4..], out var value)) return value;
            Calls.Add((name, args ?? Array.Empty<object?>()));
            var t = m.ReturnType;
            if (t == typeof(void)) return null;
            if (t == typeof(Task<bool>)) return Task.FromResult(true);
            return t.IsValueType ? Activator.CreateInstance(t) : null;
        }

        public void Raise(string eventName, params object[] args) => _handlers.GetValueOrDefault(eventName)?.DynamicInvoke(args);

        public List<byte[]> Keys(int index) => Calls.Where(c => c.Name == "SetKeyImage" && (int)c.Args[0]! == index).Select(c => (byte[])c.Args[1]!).ToList();
        public int Count(string name) => Calls.Count(c => c.Name == name);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();

    private (OverlayDeviceService Layered, PressableDevice Deck, DeckOverlayService Overlay, List<string> Seen) Create()
    {
        var inner = DispatchProxy.Create<IMasterHubDeviceService, PressableDevice>();
        var overlay = new DeckOverlayService(_clock);
        var layered = new OverlayDeviceService(inner, overlay, draw => draw());
        var seen = new List<string>();
        layered.KeyStateChanged += (i, down) => seen.Add($"key {i} {(down ? "down" : "up")}");
        layered.DialPressed += down => seen.Add($"dial {(down ? "down" : "up")}");
        return (layered, (PressableDevice)(object)inner, overlay, seen);
    }

    [Fact]
    public void WithoutADial_AMessageTakesTheTopKeys_AndAPressThereTakesItOff()
    {
        var (layered, deck, overlay, seen) = Create();
        deck.Values["IsKeypadConnected"] = true;
        byte[] first = { 1 }, newer = { 2 }, other = { 3 };
        layered.SetKeyImage(0, first);
        layered.SetKeyImage(7, other);

        overlay.SetStatus("", "CI", null);
        Assert.Equal(2, deck.Keys(0).Count);   // one short word: one key
        Assert.Empty(deck.Keys(1));

        layered.SetKeyImage(0, newer);
        layered.SetKeyImage(7, newer);
        Assert.Equal(2, deck.Keys(0).Count);
        Assert.Equal(2, deck.Keys(7).Count);   // the other keys work as usual

        deck.Raise("KeyStateChanged", 0, true);
        deck.Raise("KeyStateChanged", 0, false);
        Assert.Empty(seen);                    // the press closed the message and ran nothing
        Assert.Null(overlay.Current);
        Assert.Same(newer, deck.Keys(0)[^1]);

        deck.Raise("KeyStateChanged", 0, true);
        Assert.Equal(new[] { "key 0 down" }, seen);
    }

    [Fact]
    public void WithoutADial_TheQuestionIsReadOnTheTopKeys()
    {
        var (_, deck, overlay, _) = Create();
        deck.Values["IsKeypadConnected"] = true;

        overlay.Ask("Deploy the new build to production now?", new[] { "Yes", "No" }, null, TimeSpan.FromSeconds(30));

        Assert.NotEmpty(deck.Keys(2));                          // the text starts in the middle of the top row
        Assert.NotEqual(deck.Keys(2)[^1], deck.Keys(11)[^1]);  // the answers stay on the bottom row

        deck.Raise("KeyStateChanged", 2, true);                 // no dial to press: the text dismisses
        Assert.Null(overlay.Current);
    }

    [Fact]
    public void WithoutADial_ANotificationTakesTheWholeDeck_AndAnyKeyClosesIt()
    {
        var (layered, deck, overlay, seen) = Create();
        deck.Values["IsKeypadConnected"] = true;
        byte[] own = { 1 };
        layered.SetKeyImage(14, own);

        overlay.Notify("CI", "Build gotowy", "#00ff00", TimeSpan.FromSeconds(5));
        Assert.All(Enumerable.Range(0, 15), key => Assert.NotEmpty(deck.Keys(key)));

        deck.Raise("KeyStateChanged", 14, true);
        deck.Raise("KeyStateChanged", 14, false);
        Assert.Empty(seen);
        Assert.Null(overlay.Current);
        Assert.Same(own, deck.Keys(14)[^1]);
    }

    [Fact]
    public void KeyMessages_SplitLongText_AndStayInTheirRows()
    {
        Assert.Single(ButtonImageRenderer.RenderStatusKeys("", "OK", null));
        Assert.Equal(new[] { 0, 1 }, ButtonImageRenderer.RenderStatusKeys("CI", "OK", "#00ff00").Keys.OrderBy(k => k));

        string longText = string.Join(' ', Enumerable.Repeat("zażółć", 40));
        Assert.Equal(5, ButtonImageRenderer.RenderStatusKeys("CI", longText, null).Count);
        Assert.Equal(15, ButtonImageRenderer.RenderDeckMessage("CI", longText, null).Count);
        Assert.All(ButtonImageRenderer.RenderQuestionKeys(longText, null).Keys, key => Assert.InRange(key, 0, 9));
        Assert.InRange(ButtonImageRenderer.RenderStatusKeys("", new string('日', 60), null).Count, 2, 5);
    }

    [Fact]
    public void AShortText_IsSpreadOverTheKeys_InBigLetters()
    {
        // "Build": a key a letter on the top row; "gotowy": two letters a key, centred below
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 6, 7, 8 }, ButtonImageRenderer.RenderQuestionKeys("Build gotowy", null).Keys.OrderBy(k => k));
        // two short words share a row, with a space between them
        Assert.Equal(new[] { 0, 1, 3, 4 }, ButtonImageRenderer.RenderQuestionKeys("OK GO", null).Keys.OrderBy(k => k));
        // too long for big letters: cut at the spaces only, one word to a key
        Assert.True(ButtonImageRenderer.RenderQuestionKeys("internationalisation", null).Count < 5);
        Assert.Equal(4, ButtonImageRenderer.RenderQuestionKeys("Build gotowy do wydania", null).Count);
    }

    [Fact]
    public void WhileAMessageCoversTheDial_TheNewestPictureWaits_AndComesBack()
    {
        var (layered, deck, overlay, _) = Create();
        layered.SetDialColor(1, 2, 3);

        overlay.SetStatus("CI", "running", null);
        Assert.Equal(1, deck.Count("SetDialImage"));

        layered.SetDialColor(9, 9, 9);
        Assert.Equal(1, deck.Count("SetDialColor"));

        overlay.ClearStatus();
        Assert.Equal(2, deck.Count("SetDialColor"));
        Assert.Equal((byte)9, deck.Calls.Last(c => c.Name == "SetDialColor").Args[0]);
    }

    [Fact]
    public void AQuestion_TakesTheKeys_AndGivesThemBack()
    {
        var (layered, deck, overlay, seen) = Create();
        byte[] own = { 1 }, newer = { 2 };
        layered.SetKeyImage(11, own);

        overlay.Ask("Go?", new[] { "Yes", "No" }, null, TimeSpan.FromSeconds(30));
        Assert.Equal(2, deck.Keys(11).Count);          // its own picture, then the answer
        Assert.NotEmpty(deck.Keys(0));                 // the other keys are blank meanwhile
        layered.SetKeyImage(11, newer);
        Assert.Equal(2, deck.Keys(11).Count);          // held back

        _clock.Now += TimeSpan.FromSeconds(1);
        deck.Raise("KeyStateChanged", 0, true);        // not an answer: taken all the same
        deck.Raise("KeyStateChanged", 0, false);
        deck.Raise("KeyStateChanged", 11, true);       // "Yes"
        deck.Raise("KeyStateChanged", 11, false);      // its release belongs to the question

        Assert.Empty(seen);
        Assert.Null(overlay.Current);
        Assert.Same(newer, deck.Keys(11)[^1]);

        deck.Raise("KeyStateChanged", 11, true);
        deck.Raise("KeyStateChanged", 11, false);
        Assert.Equal(new[] { "key 11 down", "key 11 up" }, seen);
    }

    [Fact]
    public void AKeyHeldSinceBeforeTheQuestion_IsStillReleased()
    {
        var (_, deck, overlay, seen) = Create();
        deck.Raise("KeyStateChanged", 3, true);
        overlay.Ask("Go?", new[] { "OK" }, null, TimeSpan.FromSeconds(30));
        deck.Raise("KeyStateChanged", 3, false);
        Assert.Equal(new[] { "key 3 down", "key 3 up" }, seen);
    }

    [Fact]
    public void ADialPress_DismissesTheQuestion_AndOnlyThat()
    {
        var (_, deck, overlay, seen) = Create();
        string id = overlay.Ask("Go?", new[] { "OK" }, null, TimeSpan.FromSeconds(30))!;

        deck.Raise("DialPressed", true);
        deck.Raise("DialPressed", false);
        Assert.Empty(seen);
        Assert.Equal(QuestionState.Dismissed, overlay.GetQuestion(id)!.State);

        deck.Raise("DialPressed", true);
        Assert.Equal(new[] { "dial down" }, seen);
    }

    [Fact]
    public void AReplugWhileAQuestionIsOpen_DrawsItAgain()
    {
        var (_, deck, overlay, _) = Create();
        overlay.Ask("Go?", new[] { "OK" }, null, TimeSpan.FromSeconds(30));
        int drawn = deck.Keys(12).Count;

        deck.Raise("DevicesUpdated");
        Assert.Equal(drawn + 1, deck.Keys(12).Count);
    }

    [AvaloniaFact]
    public void TheDialCard_Renders_AndSavesItsSwitch()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_dialcard_" + Guid.NewGuid().ToString("N"));
        try
        {
            var profiles = new ProfileService(dir, new SecretProtectionService());
            var card = new DialValuesCardViewModel(profiles);
            var window = new Window { Width = 520, Height = 240, Content = new DialValuesCardView { DataContext = card } };
            window.Show();

            Assert.False(card.ShowValuesOnDial);
            card.ShowValuesOnDial = true;
            Assert.True(profiles.GetAppSettings().ShowValuesOnDial);
            window.Close();
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
