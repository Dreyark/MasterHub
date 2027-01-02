using Avalonia.Threading;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>What the living deck (T-23) can follow: the load of the processor and the cover of what is played. Both are read only while such a scene is seen.</summary>
public partial class CanvasViewModel
{
    private IAlbumCoverColorService? _albumCover;

    /// <summary>Someone can see the deck: it is connected and awake, or its picture is in the window.</summary>
    private bool IsSceneSeen => IsSceneActive && !_deviceService.IsStandby && (!_isUiSuspended || _deviceService.IsKeypadConnected);

    /// <summary>What the monitor has to measure for the scene.</summary>
    private MonitorMetrics SceneMetrics => IsSceneSeen && _scene!.FollowsLoad ? MonitorMetrics.Cpu : MonitorMetrics.None;

    private void InitializeSceneInputs(IAlbumCoverColorService? albumCover)
    {
        _albumCover = albumCover;
        if (_albumCover != null) _albumCover.Changed += OnAlbumCoverChanged;
    }

    /// <summary>Turns the reading of the cover on or off.</summary>
    private void SyncAlbumCover()
    {
        if (_albumCover == null || _disposed) return;
        bool wanted = IsSceneSeen && _scene!.FollowsCover;
        if (_albumCover.IsEnabled != wanted) _albumCover.IsEnabled = wanted;
    }

    /// <summary>Hands the newest values to the scene. Can come from any thread and never waits.</summary>
    private void FeedScene() => _panorama?.SetSceneInputs(_systemMonitorService.CpuUsagePercent / 100f, _albumCover?.Color);

    private void OnAlbumCoverChanged()
    {
        FeedScene();
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && IsSceneActive && _scene!.FollowsCover) ApplySceneLights();
        });
    }

    /// <summary>The window went to the tray or came back, or the keys were taken off: a scene nobody sees follows nothing.</summary>
    private void OnSceneSeenChanged()
    {
        if (!IsSceneActive || !(_scene!.FollowsLoad || _scene.FollowsCover)) return;
        Dispatcher.UIThread.Post(() => { if (!_disposed) UpdateMonitoringDemand(); });
    }

    partial void OnIsKeypadConnectedChanged(bool value) => OnSceneSeenChanged();

    private void DisposeSceneInputs()
    {
        if (_albumCover == null) return;
        _albumCover.Changed -= OnAlbumCoverChanged;
        _albumCover.IsEnabled = false;
    }
}
