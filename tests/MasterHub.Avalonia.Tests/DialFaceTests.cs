using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Looks;
using MasterHub.Core.Profiles;
using MasterHub.Core.Timers;

namespace MasterHub.UiTests;

/// <summary>T-11 on the dial: a clock or one live value, drawn only when it changed and fetched only while there is a dial to show it.</summary>
public sealed class DialFaceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_dial_face_" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string> _home = new() { ["sensor.load"] = "30" };
    private readonly LiveValueService _live;
    private DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    public DialFaceTests()
    {
        Directory.CreateDirectory(_dir);
        _live = new LiveValueService(approvals: new LiveCommandApprovalStore(Path.Combine(_dir, "commands.json")),
            homeAssistantState: id => _home.GetValueOrDefault(id), now: () => _now);
    }

    public void Dispose()
    {
        _live.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private DeckRig NewRig(bool dial = true, ITimerService? timers = null)
    {
        var rig = new DeckRig(timers: timers, liveValues: _live);
        rig.Deck.Values["IsDialConnected"] = dial;
        return rig;
    }

    private static LiveValueSettings Load() => new() { Kind = LiveValueSourceKind.HomeAssistant, EntityId = "sensor.load", Maximum = 100, WarnAt = 70, RefreshSeconds = 5, After = "%" };

    private static void ShowValue(DeckRig rig)
    {
        rig.Canvas.Dial.LoadLiveValue(Load());
        rig.Canvas.Dial.DisplayWidget = DialWidgets.LiveValue;
    }

    /// <summary>What was sent to the dial since the last look.</summary>
    private static List<string> Sent(DeckRig rig)
    {
        DeckRig.Pump();
        var log = rig.Deck.Log("SetDialImage", "SetDialColor", "SetDialImageAsync").Select(c => c[..c.IndexOf('(')]).ToList();
        rig.Deck.Clear();
        return log;
    }

    /// <summary>The service's own timer may be in the middle of a pass, which makes ours do nothing: ask until the value is there.</summary>
    private void Fetch(DeckRig rig, string expected)
    {
        _now += TimeSpan.FromSeconds(6);
        Assert.True(DeckRig.PumpUntil(() => { _ = _live.TickAsync(); return rig.Canvas.Dial.FaceText == expected; }), rig.Canvas.Dial.FaceText);
    }

    [AvaloniaFact]
    public void TheValue_IsDrawnWhenItChanges_AndNotOtherwise()
    {
        using var rig = NewRig();
        ShowValue(rig);
        Assert.Contains("SetDialImage", Sent(rig));
        Fetch(rig, "30%");
        Assert.Equal(new[] { "SetDialImage" }, Sent(rig));

        rig.Canvas.RefreshDialFace();
        Assert.Empty(Sent(rig));

        _home["sensor.load"] = "80";
        Fetch(rig, "80%");
        Assert.Equal(new[] { "SetDialImage" }, Sent(rig));

        rig.Canvas.Dial.DisplayWidget = DialWidgets.Image;
        Assert.Equal(new[] { "SetDialColor" }, Sent(rig));
        Assert.Null(rig.Canvas.Dial.FaceText);
        Assert.False(_live.IsPolling);
    }

    [AvaloniaFact]
    public void NothingIsFetched_WithoutADial_OrWhileTheDeckSleeps()
    {
        using var rig = NewRig(dial: false);
        ShowValue(rig);
        DeckRig.Pump();
        Assert.False(_live.IsPolling);

        rig.Deck.Values["IsDialConnected"] = true;
        rig.Canvas.IsDialConnected = true;   // what the canvas does when a module is put on
        DeckRig.Pump();
        Assert.True(_live.IsPolling);

        rig.Deck.Values["IsStandby"] = true;
        rig.Deck.Raise("StandbyStateChanged", true);
        Assert.False(_live.IsPolling);
        Sent(rig);
        rig.Canvas.RefreshDialFace();
        Assert.Empty(Sent(rig));
    }

    [AvaloniaFact]
    public void TheClock_IsDrawnOnceAMinute_AndNeedsOnlyTheSlowTick()
    {
        var time = new DateTime(2026, 12, 24, 9, 15, 10);
        using var rig = NewRig();
        rig.Canvas.DialNow = () => time;
        rig.Monitor.Clear();
        rig.Canvas.Dial.DisplayWidget = DialWidgets.Clock;
        Assert.Equal("09:15", rig.Canvas.Dial.FaceText);
        Assert.Contains("set_IsEnabled(True)", rig.Monitor.Log("set_IsEnabled"));
        Assert.Contains("set_RequiredMetrics(None)", rig.Monitor.Log("set_RequiredMetrics"));
        Sent(rig);

        time = time.AddSeconds(30);
        rig.Monitor.Raise("MetricsUpdated");
        Assert.Empty(Sent(rig));

        time = time.AddSeconds(30);
        rig.Monitor.Raise("MetricsUpdated");
        Assert.Equal(new[] { "SetDialImage" }, Sent(rig));
        Assert.Equal("09:16", rig.Canvas.Dial.FaceText);
    }

    [AvaloniaFact]
    public void ARunningTimer_GoesFirst_AndTheValueComesBack()
    {
        var clock = TimeSpan.Zero;
        using var rig = NewRig(timers: new TimerService(() => clock));
        rig.Pick(rig.Save("Tea", new[] { new KeyAssignmentModel { Action = MasterHub.Core.Actions.DeckActionType.TimerCountdown, Timer = new TimerSettings { TotalSeconds = 60 } } }));
        ShowValue(rig);
        rig.Canvas.Dial.ShowTimers = true;
        Fetch(rig, "30%");

        rig.Canvas.RunTimerCommand(rig.Key(0), TimerCommand.StartPause);
        Assert.Equal("01:00", rig.Canvas.Dial.FaceText);
        Sent(rig);
        rig.Canvas.RefreshDialFace();
        Assert.Empty(Sent(rig));   // the value waits

        rig.Canvas.RunTimerCommand(rig.Key(0), TimerCommand.StartPause);
        Assert.Equal("30%", rig.Canvas.Dial.FaceText);
    }

    [AvaloniaFact]
    public void AnOwnPicture_DoesNotStopAColourRule_FromReachingTheRingOfTheClock()
    {
        string picture = Path.Combine(_dir, "face.png");
        using (var bitmap = new SkiaSharp.SKBitmap(8, 8))
        using (var file = File.Create(picture)) bitmap.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
        using var rig = NewRig();
        rig.Canvas.Dial.ImagePath = picture;
        Sent(rig);
        rig.Canvas.Dial.ColorHex = "#112233";
        Assert.Empty(Sent(rig));   // the picture stays

        rig.Canvas.Dial.DisplayWidget = DialWidgets.Clock;
        Sent(rig);
        rig.Canvas.Dial.ColorHex = "#445566";
        Assert.Equal(new[] { "SetDialImage" }, Sent(rig));
    }

    [AvaloniaFact]
    public void TheChoice_IsSavedWithTheProfile_AndSwitchingProfilesSwitchesTheSource()
    {
        using var rig = NewRig();
        var plain = rig.Save("Plain", Array.Empty<KeyAssignmentModel>());
        var board = rig.Save("Board", Array.Empty<KeyAssignmentModel>());
        rig.Pick(board);
        ShowValue(rig);
        Assert.True(_live.IsPolling);

        rig.Pick(plain);
        Assert.False(_live.IsPolling);
        Assert.Equal(DialWidgets.Image, rig.Canvas.Dial.DisplayWidget);
        var saved = rig.Profiles.GetAllProfiles().Single(p => p.Id == board.Id).Dial;
        Assert.Equal((DialWidgets.LiveValue, "sensor.load"), (saved.DisplayWidget, saved.LiveValue?.EntityId));
        Assert.Null(rig.Profiles.GetAllProfiles().Single(p => p.Id == plain.Id).Dial.LiveValue);

        rig.Pick(saved is null ? board : rig.Profiles.GetAllProfiles().Single(p => p.Id == board.Id));
        Assert.True(_live.IsPolling);
        Fetch(rig, "30%");
    }

    [AvaloniaFact]
    public void RulesOfAKnobOrOfTheDial_WorkFromTheMomentTheProfileIsLoaded()
    {
        using var rig = NewRig();
        var ruled = rig.Save("Ruled", Array.Empty<KeyAssignmentModel>());
        ruled.Dial.LookRules = new() { new KeyLookRule { When = new KeyLookCondition { Kind = LookConditionKind.CpuAbove, Threshold = 50 }, BackgroundColorHex = "#B3261E" } };
        rig.Profiles.SaveProfile(ruled);
        rig.Monitor.Clear();

        rig.Pick(ruled);

        Assert.True(rig.Canvas.IsLookTimerRunning);
        Assert.Contains("Cpu", rig.Monitor.Log("set_RequiredMetrics").Last());
    }

    [AvaloniaFact]
    public void ATurn_GoesThroughTheScreens_AndOnlyTheValueOnTheScreenIsFetched()
    {
        using var rig = NewRig();
        var time = new DateTime(2026, 12, 25, 9, 15, 0);
        rig.Canvas.DialNow = () => time;
        var profile = rig.Save("Screens", Array.Empty<KeyAssignmentModel>());
        profile.Dial = new DialAssignmentModel
        {
            RotateAction = RollerActionType.DialFaces, DisplayWidget = DialWidgets.Clock, ColorHex = "#112233",
            MoreFaces = [new() { Widget = DialWidgets.LiveValue, LiveValue = Load() }, new() { Widget = DialWidgets.Image }]
        };
        rig.Profiles.SaveProfile(profile);
        rig.Pick(profile);
        Assert.Equal("09:15", rig.Canvas.Dial.FaceText);
        Assert.False(_live.IsPolling);
        Sent(rig);

        rig.Canvas.OnDialRotated(3);   // a fast turn is still one screen
        Assert.True(_live.IsPolling);
        Assert.Contains("SetDialImage", Sent(rig));
        Fetch(rig, "30%");
        Sent(rig);

        rig.Canvas.OnDialRotated(1);
        Assert.False(_live.IsPolling);
        Assert.Equal(new[] { "SetDialColor" }, Sent(rig));
        Assert.Null(rig.Canvas.Dial.FaceText);

        rig.Canvas.OnDialRotated(1);
        Assert.Equal("09:15", rig.Canvas.Dial.FaceText);
        rig.Canvas.OnDialRotated(-1);
        rig.Canvas.OnDialRotated(-1);
        Assert.Equal("30%", rig.Canvas.Dial.FaceText);   // what was read before is there at once

        rig.Canvas.SaveCurrentStateToActiveProfile();
        var saved = rig.Profiles.GetAllProfiles().Single(p => p.Id == profile.Id).Dial;
        Assert.Equal(DialWidgets.Clock, saved.DisplayWidget);
        Assert.Equal(new[] { DialWidgets.LiveValue, DialWidgets.Image }, saved.MoreFaces!.Select(f => f.Widget));
        Assert.Equal("sensor.load", saved.MoreFaces![0].LiveValue!.EntityId);
    }

    [AvaloniaFact]
    public void WithOneScreen_ATurnDrawsNothing()
    {
        using var rig = NewRig();
        rig.Canvas.Dial.RotateAction = RollerActionType.DialFaces;
        rig.Canvas.Dial.DisplayWidget = DialWidgets.Clock;
        Sent(rig);
        rig.Canvas.OnDialRotated(1);
        Assert.Empty(Sent(rig));
    }

    [AvaloniaFact]
    public void ScreensAreAddedAndRemoved_AndTheOneBeingEditedIsShown()
    {
        LocalizationHere("pl");
        var dial = new DialItemViewModel { DisplayWidget = DialWidgets.Clock, RotateAction = RollerActionType.MasterVolume };
        int changes = 0;
        dial.FaceChangedCallback = () => changes++;

        dial.AddFaceCommand.Execute(null);
        Assert.Equal((1, RollerActionType.MasterVolume, DialWidgets.LiveValue), (changes, dial.RotateAction, dial.ShownWidget));
        Assert.True(dial.NeedsTurnJob);   // the volume is not taken away without a word
        dial.TurnThroughFacesCommand.Execute(null);
        Assert.Equal(RollerActionType.DialFaces, dial.RotateAction);
        Assert.False(dial.NeedsTurnJob);
        dial.MoreFaces[0].LiveEditor.SelectedSource = dial.LiveEditor.Sources.First(s => s.Kind == LiveValueSourceKind.Weather);
        dial.MoreFaces[0].LiveEditor.City = "Gdynia";
        dial.MoreFaces[0].LiveEditor.Caption = "Gdynia";
        Assert.Equal("Gdynia", dial.ShownLiveSettings.City);
        Assert.Equal("", dial.LiveSettings.City);

        dial.RotateAction = RollerActionType.MasterVolume;
        Assert.True(dial.NeedsTurnJob);
        (dial.RotateAction, dial.RotateModes) = (RollerActionType.Modes, "MasterVolume, DialFaces");
        Assert.False(dial.NeedsTurnJob);
        dial.RotateAction = RollerActionType.MasterVolume;
        Assert.True(File.Exists(Shot.Render(new DialInspectorView { DataContext = dial }, "inspector_dial_faces", 340, 1500)));

        for (int i = 0; i < 9; i++) dial.AddFaceCommand.Execute(null);
        Assert.Equal(DialAssignmentModel.MaxMoreFaces, dial.MoreFaces.Count);
        Assert.False(dial.CanAddFace);
        while (dial.HasMoreFaces) dial.MoreFaces[^1].RemoveCommand.Execute(null);
        Assert.Equal(DialWidgets.Clock, dial.ShownWidget);
        Assert.Null(dial.ToMoreFaces());

        dial.RotateAction = RollerActionType.None;
        dial.AddFaceCommand.Execute(null);
        Assert.Equal(RollerActionType.DialFaces, dial.RotateAction);
    }

    [AvaloniaFact]
    public void TheEditorOfTheDial_ChangesTheDial_AndHasNoFieldsForAPress()
    {
        var dial = new DialItemViewModel { DisplayWidget = DialWidgets.LiveValue };
        int changes = 0;
        dial.FaceChangedCallback = () => changes++;

        dial.LiveEditor.SelectedSource = dial.LiveEditor.Sources.First(s => s.Kind == LiveValueSourceKind.Weather);
        dial.LiveEditor.City = "Oslo";
        dial.LiveEditor.MaximumText = "40";

        Assert.Equal(3, changes);
        Assert.Equal(("Oslo", 40d), (dial.ToLiveModel()!.City, dial.LiveSettings.Maximum));
        Assert.True(dial.LiveEditor.IsDial);
        Assert.False(dial.LiveEditor.IsKey);

        dial.SelectedFace = dial.Faces.First(f => f.Widget == DialWidgets.Clock);
        Assert.Null(dial.ToLiveModel());
        dial.SelectedFace = null!;   // a list does this while its entries change
        Assert.Equal(DialWidgets.Clock, dial.DisplayWidget);
    }

    [AvaloniaFact]
    public void TheInspector_Renders()
    {
        LocalizationHere("pl");
        var dial = new DialItemViewModel { DisplayWidget = DialWidgets.LiveValue };
        dial.LoadLiveValue(Load());
        Assert.True(File.Exists(Shot.Render(new DialInspectorView { DataContext = dial }, "inspector_dial_live", 340, 1500)));
    }

    private static void LocalizationHere(string language) => MasterHub.Core.Localization.LocalizationService.LanguageHere.Value = language;
}
