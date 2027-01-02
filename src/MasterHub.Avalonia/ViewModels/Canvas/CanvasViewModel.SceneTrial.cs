using System;
using Avalonia.Threading;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// A scene that is only tried out (T-23): it is on the deck for 20 seconds and puts itself away again unless it is kept. Until then the profile
/// keeps what it had, also when it is saved for another reason meanwhile.
/// </summary>
public partial class CanvasViewModel
{
    internal const int SceneTrialSeconds = 20;

    /// <summary>What the page showed before the trial.</summary>
    private (DeckWallpaperMode Mode, DeckSceneModel? Scene)? _beforeTrial;
    private DateTime _trialEndsUtc;
    private DispatcherTimer? _trialClock;

    /// <summary>The time; tests set it.</summary>
    internal Func<DateTime> TrialNow { get; set; } = () => DateTime.UtcNow;

    internal bool IsTryingScene => _beforeTrial != null;

    // what belongs in the profile
    private DeckWallpaperMode SavedWallpaperMode => _beforeTrial?.Mode ?? WallpaperMode;
    private DeckSceneModel? SavedScene => (_beforeTrial is { } before ? before.Scene : _scene)?.Clone();

    /// <summary>Shows a scene without saving it. A change while it is tried starts the 20 seconds again.</summary>
    internal void TryScene(DeckSceneModel model)
    {
        _beforeTrial ??= (WallpaperMode, _scene?.Clone());
        _trialEndsUtc = TrialNow().AddSeconds(SceneTrialSeconds);
        ApplyScene(model);

        if (_trialClock == null)
        {
            _trialClock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _trialClock.Tick += (_, _) => OnTrialClock();
        }
        _trialClock.Start();
        OnTrialClock();
    }

    internal void OnTrialClock()
    {
        if (!IsTryingScene) return;
        int left = (int)Math.Ceiling((_trialEndsUtc - TrialNow()).TotalSeconds);
        if (left <= 0) PutBackScene();
        else SceneEditor.ShowTrial(left);
    }

    /// <summary>The scene stays and is saved.</summary>
    internal void KeepScene()
    {
        if (!IsTryingScene) return;
        EndSceneTrial();
        SavePanoramaToProfile();
    }

    /// <summary>What the page showed before comes back. The profile never changed.</summary>
    internal void PutBackScene()
    {
        if (_beforeTrial is not { } before) return;
        EndSceneTrial();
        _scene = before.Scene;
        WallpaperMode = before.Mode;
        SceneEditor.Load(_scene, IsSceneActive);

        if (!IsSceneActive)
        {
            ShowWallpaperOrKeys();
            return;
        }

        SyncPanoramicWallpaperStateToKeys();
        UpdateMonitoringDemand();
        StartScene();
        ApplySceneLights();
    }

    private void EndSceneTrial()
    {
        _trialClock?.Stop();
        if (_beforeTrial == null) return;
        _beforeTrial = null;
        SceneEditor.ShowTrial(0);
    }
}
