using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>The living deck (T-23) on the canvas: chosen in the wallpaper tab, kept per page, lights in its colour when asked for.</summary>
public sealed class SceneCanvasTests : IDisposable
{
    private readonly DeckRig _rig = new();

    public void Dispose()
    {
        _rig.Canvas.Panorama?.Stop();
        _rig.Dispose();
    }

    private void Pick(DeckSceneKind kind)
    {
        var editor = _rig.Canvas.SceneEditor;
        editor.PickCommand.Execute(editor.Choices.Single(c => c.Kind == kind));
        DeckRig.Pump();
    }

    private int Count(string name) { lock (_rig.Deck.Calls) return _rig.Deck.Calls.Count(c => c.Name == name); }

    [AvaloniaFact]
    public void APickedScene_IsSentAsAWholePanel_AndSavedOnThePage()
    {
        _rig.Key(0).AssignedAction = DeckActionType.MediaNext;
        _rig.Deck.Clear();

        Pick(DeckSceneKind.Rain);

        Assert.True(_rig.Canvas.IsSceneActive);
        Assert.True(Count("SetPanoramicWallpaper") >= 1);
        Assert.Equal(0, Count("SetKeyImage"));
        var page = _rig.Profiles.GetActiveProfile().Pages[0];
        Assert.Equal((DeckWallpaperMode.Scene, DeckSceneKind.Rain), (page.WallpaperMode, page.Scene!.Kind));
        Assert.Single(_rig.Canvas.SceneEditor.Choices, c => c.IsShown);
        Assert.Same(_rig.Canvas.SceneEditor, _rig.Key(3).SceneEditor);
    }

    [AvaloniaFact]
    public void TurnedOff_TheKeysComeBack()
    {
        Pick(DeckSceneKind.Snow);
        _rig.Deck.Clear();

        _rig.Canvas.SceneEditor.TurnOffCommand.Execute(null);
        DeckRig.Pump();

        Assert.False(_rig.Canvas.IsSceneActive);
        Assert.False(_rig.Canvas.Panorama!.HasSource);
        Assert.Equal(15, Count("SetKeyImage"));
        var page = _rig.Profiles.GetActiveProfile().Pages[0];
        Assert.Equal(DeckWallpaperMode.PerKey, page.WallpaperMode);
        Assert.Null(page.Scene);
    }

    [AvaloniaFact]
    public void TheWallpaperOfThePage_ComesBack_WhenTheSceneIsTurnedOff()
    {
        string path = Path.Combine(Path.GetTempPath(), "mh_scene_" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(path, ButtonImageRenderer.GetBlankPanoramicJpeg());
        try
        {
            _rig.Canvas.ApplyPanoramicWallpaper(path);
            Pick(DeckSceneKind.Stars);
            Assert.False(_rig.Canvas.IsPanoramicWallpaperActive);
            Assert.False(_rig.Key(0).IsPanoramicWallpaperActive);

            _rig.Canvas.SceneEditor.TurnOffCommand.Execute(null);
            Assert.True(_rig.Canvas.IsPanoramicWallpaperActive);

            Pick(DeckSceneKind.Stars);
            _rig.Canvas.ApplyPanoramicWallpaper(path);   // choosing a file ends the scene
            Assert.False(_rig.Canvas.IsSceneActive);
            Assert.False(_rig.Canvas.SceneEditor.IsOn);
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void EachProfile_HasItsOwnScene()
    {
        var plain = _rig.Save("plain", Array.Empty<KeyAssignmentModel>());
        var living = _rig.Save("living", Array.Empty<KeyAssignmentModel>());
        _rig.Pick(living);
        Pick(DeckSceneKind.Embers);
        _rig.Canvas.SceneEditor.Speed = 250;

        _rig.Pick(plain);
        Assert.False(_rig.Canvas.IsSceneActive);
        Assert.False(_rig.Canvas.SceneEditor.IsOn);
        Assert.False(_rig.Canvas.Panorama!.HasSource);

        _rig.Pick(living);
        Assert.True(_rig.Canvas.IsSceneActive);
        Assert.Equal(DeckSceneKind.Embers, _rig.Canvas.SceneEditor.ToModel().Kind);
        Assert.Equal(250, _rig.Canvas.SceneEditor.Speed);   // the change of the slider was saved with the switch
    }

    [AvaloniaFact]
    public void ASceneSetThroughTheApi_IsShown_AndNotUndoneByTheStudio()
    {
        string dir = Path.Combine(Path.GetTempPath(), "mh_scene_api_" + Guid.NewGuid().ToString("N"));
        var secrets = new SecretProtectionService();
        using var server = new LocalApiServer(_rig.Profiles, secrets, options: new LocalApiOptions { PreferredPort = 0, BaseDirectory = dir })
        {
            Host = new LocalApiHost(new ProfilesPageViewModel(_rig.Profiles), _rig.Canvas, _rig.Profiles)
        };
        server.Start();
        using var client = new LocalApiClient(ApiConnection.Read(dir, secrets));
        void Send(SceneRequest request)
        {
            var sent = client.SetSceneAsync(_rig.Profiles.GetActiveProfile().Id, request);
            Assert.True(DeckRig.PumpUntil(() => sent.IsCompleted));   // the server asks the window's thread
            Assert.Equal(1, sent.GetAwaiter().GetResult().Pages);
        }

        try
        {
            _rig.Key(3).CustomTitle = "Mine";   // not saved yet
            Send(new SceneRequest { Kind = "snow", Speed = 200, LightsFollow = true });

            Assert.True(_rig.Canvas.IsSceneActive);
            Assert.True(_rig.Canvas.SceneEditor.IsOn);
            Assert.Equal(3, _rig.Canvas.LightingTargetsInEffect.Count);
            Assert.Equal("Mine", _rig.Key(3).CustomTitle);
            _rig.Canvas.SaveCurrentStateToActiveProfile();
            Assert.Equal((DeckSceneKind.Snow, 200), (_rig.Profiles.GetActiveProfile().Pages[0].Scene!.Kind, _rig.Profiles.GetActiveProfile().Pages[0].Scene!.Speed));

            _rig.Deck.Clear();
            Send(new SceneRequest { Clear = true });
            Assert.False(_rig.Canvas.IsSceneActive);
            Assert.False(_rig.Canvas.Panorama!.HasSource);
            Assert.True(Count("SetKeyImage") >= 15);
            Assert.Empty(_rig.Canvas.LightingTargetsInEffect);
            _rig.Canvas.SaveCurrentStateToActiveProfile();
            Assert.Null(_rig.Profiles.GetActiveProfile().Pages[0].Scene);
        }
        finally { server.Stop(); try { Directory.Delete(dir, true); } catch { } }
    }

    [AvaloniaFact]
    public void TheLights_FollowOnlyWhenAsked_AndGoBack()
    {
        Pick(DeckSceneKind.Embers);
        Assert.Empty(_rig.Canvas.LightingTargetsInEffect);

        _rig.Deck.Clear();
        _rig.Canvas.SceneEditor.LightsFollow = true;
        Assert.Equal(3, _rig.Canvas.LightingTargetsInEffect.Count);
        Assert.Equal(1, Count("SetBaseLedColor"));
        Assert.Equal(5, Count("SetSliderLedColor"));
        string saved = _rig.Canvas.BaseStation.ColorHex;

        _rig.Canvas.SceneEditor.TurnOffCommand.Execute(null);
        Assert.Empty(_rig.Canvas.LightingTargetsInEffect);
        Assert.Equal(saved, _rig.Canvas.BaseStation.ColorHex);   // the profile's colour was never touched
    }

    [AvaloniaFact]
    public void ThePickedColour_BelongsToItsScene()
    {
        Pick(DeckSceneKind.Rain);
        var editor = _rig.Canvas.SceneEditor;
        editor.Color = global::Avalonia.Media.Color.Parse("#FF00AA");
        Assert.Equal("#FF00AA", editor.ToModel().ColorHex);
        Pick(DeckSceneKind.Snow);
        Assert.False(editor.HasOwnColor);
    }

    [AvaloniaFact]
    public void ThePanel_Renders()
    {
        Pick(DeckSceneKind.Aurora);
        Shot.Render(new DeckSceneSettingsView { DataContext = _rig.Canvas.SceneEditor }, "deck_scene_settings", 340, 620);
    }

    // ── what a scene follows ────────────────────────────────────────────────────────────────

    private object? LastSet(System.Collections.IEnumerable calls, string name) =>
        calls.Cast<(string Name, object?[] Args)>().LastOrDefault(c => c.Name == "set_" + name).Args?[0];

    private MonitorMetrics Measured => (MonitorMetrics)LastSet(_rig.Monitor.Calls, "RequiredMetrics")!;

    [AvaloniaFact]
    public void TheProcessor_IsMeasured_OnlyWhileASceneFollowsIt()
    {
        Pick(DeckSceneKind.Rain);
        Assert.Equal(MonitorMetrics.None, Measured);

        _rig.Canvas.SceneEditor.FollowsLoad = true;
        Assert.Equal(MonitorMetrics.Cpu, Measured);
        Assert.Equal(true, LastSet(_rig.Monitor.Calls, "IsEnabled"));

        _rig.Canvas.IsUiSuspended = true;   // in the tray and no keys: nobody sees it
        DeckRig.Pump();
        Assert.Equal(MonitorMetrics.None, Measured);
        _rig.Canvas.IsUiSuspended = false;
        DeckRig.Pump();
        Assert.Equal(MonitorMetrics.Cpu, Measured);

        _rig.Canvas.SceneEditor.TurnOffCommand.Execute(null);
        Assert.Equal(MonitorMetrics.None, Measured);
    }

    [AvaloniaFact]
    public void TheCover_IsRead_OnlyWhileASceneFollowsIt_AndColoursTheLights()
    {
        var values = _rig.Cover.Values;
        Pick(DeckSceneKind.Rain);
        Assert.Null(LastSet(_rig.Cover.Calls, "IsEnabled"));

        _rig.Canvas.SceneEditor.LightsFollow = true;
        _rig.Canvas.SceneEditor.FollowsCover = true;
        Assert.Equal(true, LastSet(_rig.Cover.Calls, "IsEnabled"));
        values["IsEnabled"] = true;

        _rig.Deck.Clear();
        values["Color"] = (SkiaSharp.SKColor?)new SkiaSharp.SKColor(0xD8, 0x2B, 0x55);
        _rig.Cover.Raise("Changed");
        DeckRig.Pump();
        var edge = _rig.Deck.Calls.Last(c => c.Name == "SetBaseLedColor").Args;
        var (r, g, b) = ColorStudioHelper.CalibrateForHardwareLed(0xD8, 0x2B, 0x55);
        Assert.Equal(new[] { r, g, b }, edge.OfType<byte>().Take(3));
        Assert.Equal("", _rig.Canvas.SceneEditor.ToModel().ColorHex);   // the colour is not written into the scene

        _rig.Deck.Raise("StandbyStateChanged", true);
        Assert.Equal(false, LastSet(_rig.Cover.Calls, "IsEnabled"));
    }

    [AvaloniaFact]
    public void AWallpaperFromAFile_EndsWhatTheSceneFollowed()
    {
        string path = Path.Combine(Path.GetTempPath(), "mh_scene_" + Guid.NewGuid().ToString("N") + ".jpg");
        File.WriteAllBytes(path, ButtonImageRenderer.GetBlankPanoramicJpeg());
        try
        {
            Pick(DeckSceneKind.Rain);
            _rig.Canvas.SceneEditor.FollowsLoad = true;
            _rig.Canvas.ApplyPanoramicWallpaper(path);
            Assert.Equal(MonitorMetrics.None, Measured);
        }
        finally { File.Delete(path); }
    }

    // ── trying out ──────────────────────────────────────────────────────────────────────────

    private DateTime _now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
    private KeyPageModel Page => _rig.Profiles.GetActiveProfile().Pages[0];

    private void Try(DeckSceneKind kind)
    {
        _rig.Canvas.TrialNow = () => _now;
        _rig.Canvas.SceneEditor.TryFirst = true;
        Pick(kind);
    }

    private void Wait(int seconds)
    {
        _now = _now.AddSeconds(seconds);
        _rig.Canvas.OnTrialClock();
        DeckRig.Pump();
    }

    [AvaloniaFact]
    public void ATriedScene_PutsItselfAway_AndIsNeverSaved()
    {
        Try(DeckSceneKind.Rain);
        Assert.True(_rig.Canvas.IsSceneActive);
        Assert.True(_rig.Canvas.SceneEditor.IsTrying);
        Assert.Contains("20", _rig.Canvas.SceneEditor.TrialText);

        _rig.Key(3).CustomTitle = "Mine";
        _rig.Canvas.SaveCurrentStateToActiveProfile();   // saved for another reason meanwhile
        Assert.Equal((DeckWallpaperMode.PerKey, null), (Page.WallpaperMode, Page.Scene));
        Assert.Equal(DeckWallpaperMode.PerKey, _rig.Profiles.GetActiveProfile().WallpaperMode);

        Wait(19);
        Assert.True(_rig.Canvas.IsSceneActive);
        _rig.Deck.Clear();
        Wait(1);
        Assert.False(_rig.Canvas.IsSceneActive);
        Assert.False(_rig.Canvas.SceneEditor.IsTrying);
        Assert.False(_rig.Canvas.SceneEditor.IsOn);
        Assert.False(_rig.Canvas.Panorama!.HasSource);
        Assert.Equal(15, Count("SetKeyImage"));
        Assert.Equal("Mine", _rig.Key(3).CustomTitle);
    }

    [AvaloniaFact]
    public void AChange_StartsTheTimeAgain_AndKeepSaves()
    {
        Try(DeckSceneKind.Rain);
        Wait(15);
        _rig.Canvas.SceneEditor.Speed = 200;
        Wait(15);
        Assert.True(_rig.Canvas.IsTryingScene);
        Assert.Null(Page.Scene);

        _rig.Canvas.SceneEditor.KeepCommand.Execute(null);
        Assert.False(_rig.Canvas.SceneEditor.IsTrying);
        Assert.Equal((DeckWallpaperMode.Scene, DeckSceneKind.Rain, 200), (Page.WallpaperMode, Page.Scene!.Kind, Page.Scene.Speed));
        Wait(60);
        Assert.True(_rig.Canvas.IsSceneActive);
    }

    [AvaloniaFact]
    public void TheSceneBefore_ComesBack_WithItsSettings()
    {
        Pick(DeckSceneKind.Snow);
        _rig.Canvas.SceneEditor.Density = 200;
        Try(DeckSceneKind.Rain);
        Try(DeckSceneKind.Waves);   // one after another: what was there before the first counts
        _rig.Canvas.SaveCurrentStateToActiveProfile();
        Assert.Equal((DeckSceneKind.Snow, 200), (Page.Scene!.Kind, Page.Scene.Density));

        _rig.Canvas.SceneEditor.ReturnCommand.Execute(null);
        Assert.True(_rig.Canvas.IsSceneActive);
        var shown = _rig.Canvas.SceneEditor.ToModel();
        Assert.Equal((DeckSceneKind.Snow, 200), (shown.Kind, shown.Density));
        Assert.True(_rig.Canvas.Panorama!.HasSource);
    }

    [AvaloniaFact]
    public void AnotherProfile_EndsTheTrial_WithoutSavingIt()
    {
        var other = _rig.Save("other", Array.Empty<KeyAssignmentModel>());
        var first = _rig.Profiles.GetActiveProfile();
        Try(DeckSceneKind.Rain);

        _rig.Pick(other);
        Assert.False(_rig.Canvas.IsTryingScene);
        Assert.False(_rig.Canvas.IsSceneActive);
        Wait(60);

        _rig.Pick(first);
        Assert.False(_rig.Canvas.IsSceneActive);
        Assert.Null(Page.Scene);
    }

    [AvaloniaFact]
    public void TurnedOff_WhileTried_ThePageHasNoScene()
    {
        Pick(DeckSceneKind.Snow);
        Try(DeckSceneKind.Rain);
        _rig.Canvas.SceneEditor.TurnOffCommand.Execute(null);
        Assert.False(_rig.Canvas.IsTryingScene);
        Wait(60);
        Assert.False(_rig.Canvas.IsSceneActive);
        Assert.Null(Page.Scene);
    }

    // ── presets ─────────────────────────────────────────────────────────────────────────────

    [AvaloniaFact]
    public void APreset_BringsTheWholeSceneBack_InAnotherProfile()
    {
        var editor = _rig.Canvas.SceneEditor;
        Pick(DeckSceneKind.Embers);
        editor.Speed = 60;
        editor.FollowsLoad = true;
        Assert.False(editor.SavePresetCommand.CanExecute(null));
        editor.PresetName = "Fireplace";
        editor.SavePresetCommand.Execute(null);
        Assert.Equal("", editor.PresetName);
        Assert.True(editor.HasPresets);

        _rig.Pick(_rig.Save("other", Array.Empty<KeyAssignmentModel>()));
        editor.UsePresetCommand.Execute(editor.Presets.Single());
        Assert.Equal((DeckSceneKind.Embers, 60, true), (Page.Scene!.Kind, Page.Scene.Speed, Page.Scene.FollowsLoad));
        editor.Speed = 300;   // the page's scene is a copy
        Assert.Equal(60, editor.Presets.Single().Scene.Speed);
    }

    [AvaloniaFact]
    public void AllSettings_Render()
    {
        Try(DeckSceneKind.Aurora);
        var editor = _rig.Canvas.SceneEditor;
        foreach (string name in new[] { "Evening", "A preset with a rather long name, 40 chars" }) { editor.PresetName = name; editor.SavePresetCommand.Execute(null); }
        Shot.Render(new DeckSceneSettingsView { DataContext = editor }, "deck_scene_presets", 340, 1000);
    }
}
