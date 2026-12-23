using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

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
}
