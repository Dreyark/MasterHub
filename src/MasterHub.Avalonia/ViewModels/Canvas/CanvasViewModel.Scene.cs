using MasterHub.Avalonia.ViewModels.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.Devices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using MasterHub.Core.Rendering.Scenes;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The living deck (T-23): a scene that moves behind the keys of a page. It goes the same way as a moving wallpaper: the compositor lays the
/// keys' labels over it and sends one picture for the whole panel.
/// </summary>
public partial class CanvasViewModel
{
    private DeckSceneModel? _scene;

    /// <summary>The lights are in the colour of the scene and have to be given back.</summary>
    private bool _sceneLights;

    /// <summary>The editor in the wallpaper tab; one for the whole deck.</summary>
    public DeckSceneViewModel SceneEditor => _sceneEditor ??= new DeckSceneViewModel(_profileService, _confirmDialog)
    {
        Changed = ApplyScene, TurnedOff = ClearScene, Tried = TryScene, Kept = KeepScene, PutBack = PutBackScene
    };

    private DeckSceneViewModel? _sceneEditor;

    public bool IsSceneActive => WallpaperMode == DeckWallpaperMode.Scene && _scene != null;

    /// <summary>The panel is painted as a whole (a wallpaper or a scene); the keys only add their labels to it.</summary>
    private bool IsPanelComposed => IsPanoramicWallpaperActive || IsSceneActive;

    /// <summary>Shows a scene on this page, or takes over its new colour, speed and amount.</summary>
    internal void ApplyScene(DeckSceneModel model)
    {
        bool isNew = !IsSceneActive || _scene!.Kind != model.Kind;
        bool otherInputs = isNew || _scene!.FollowsLoad != model.FollowsLoad || _scene.FollowsCover != model.FollowsCover;
        _scene = model.Clone();
        WallpaperMode = DeckWallpaperMode.Scene;
        SyncPanoramicWallpaperStateToKeys();   // the file wallpaper, if any, waits until the scene is switched off

        if (otherInputs) UpdateMonitoringDemand();

        if (!IsTryingScene)   // a trial is saved when it is kept
        {
            if (isNew || IsInsideFolder) SavePanoramaToProfile();
            else ScheduleAutoSave();   // a slider is being dragged
        }

        if (isNew) StartScene();
        else _panorama?.SetScene(_scene, PanoramaFps, IsPortraitLayout);
        ApplySceneLights();
    }

    /// <summary>Back to the wallpaper the page had, or to plain keys.</summary>
    internal void ClearScene()
    {
        EndSceneTrial();
        _scene = null;
        WallpaperMode = string.IsNullOrWhiteSpace(PanoramicWallpaperPath) ? DeckWallpaperMode.PerKey : DeckWallpaperMode.PanoramicDeck;
        SavePanoramaToProfile();
        ShowWallpaperOrKeys();
    }

    /// <summary>The scene is gone: the file wallpaper of the page is shown, or the keys alone.</summary>
    private void ShowWallpaperOrKeys()
    {
        SyncPanoramicWallpaperStateToKeys();
        ApplySceneLights();
        UpdateMonitoringDemand();

        if (IsPanoramicWallpaperActive && System.IO.File.Exists(PanoramicWallpaperPath))
        {
            RestartPanorama();
            return;
        }

        StopPanorama();
        BlankPanelAfterWallpaper();
        foreach (var key in Keys) RenderKeyVisual(key, sendToHardware: true);
    }

    /// <summary>Takes over the scene of the page (or profile) that is being loaded.</summary>
    private void LoadScene(DeckWallpaperMode mode, DeckSceneModel? saved)
    {
        EndSceneTrial();   // what is loaded now takes its place
        _scene = mode == DeckWallpaperMode.Scene ? saved?.Clone() ?? new DeckSceneModel() : null;
        SceneEditor.Load(_scene, _scene != null);
    }

    /// <summary>Draws the labels of the keys and starts the scene behind them.</summary>
    private void StartScene()
    {
        if (!IsSceneActive) return;

        var panorama = _panorama ??= CreatePanorama();
        _panoramaVersion++;   // a wallpaper that is still being decoded is dropped
        _panoramaAdjusting = false;
        _panelHoldsWallpaper = true;
        foreach (var key in Keys) RenderKeyVisual(key, sendToHardware: false);
        FeedScene();
        panorama.SetScene(_scene!, PanoramaFps, IsPortraitLayout);
    }

    /// <summary>The edge light, the faders and the knobs take the colour of the scene, or go back to the profile when it is gone.</summary>
    private void ApplySceneLights()
    {
        if (_lightsOverride) return;   // lights set from the CLI stay

        if (IsSceneActive && _scene!.LightsFollow)
        {
            var c = DeckScene.ColorOf(_scene, _albumCover?.Color);
            var command = new LightingCommand(LightingTarget.Faders, LedEffect.Static, $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}", null);
            ApplyLighting(command);
            ApplyLighting(command with { Target = LightingTarget.Knobs });
            if (_statusLight == null) ApplyLighting(command with { Target = LightingTarget.Base });   // a status light covers the edge
            _sceneLights = true;
        }
        else if (_sceneLights)
        {
            _sceneLights = false;
            ApplyLighting(new LightingCommand(LightingTarget.All, null, null, null));
        }
    }
}
