using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Threading;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The wallpaper of the whole keypad: a still picture, a GIF or a video, zoomed and moved as one piece, with the text of the keys laid over it.
/// The wallpaper and the overlays of the keys are composed into one 480 x 272 picture that is sent to the keypad.
/// </summary>
public partial class CanvasViewModel
{
    private PanoramaDeck? _panorama;
    private int _panoramaVersion;
    private DispatcherTimer? _panoramaTransformTimer;

    /// <summary>How fast a moving wallpaper plays (frames per second).</summary>
    internal const int PanoramaFps = 10;

    internal PanoramaDeck? Panorama => _panorama;

    public void SyncPanoramicWallpaperStateToKeys()
    {
        bool isActive = IsPanoramicWallpaperActive;
        foreach (var k in Keys)
        {
            k.SetPanoramicState(isActive, PanoramicWallpaperPath, PanoramicWallpaperFitMode,
                PanoramicWallpaperScale, PanoramicWallpaperOffsetX, PanoramicWallpaperOffsetY);
        }
    }

    public void ApplyPanoramicWallpaper(string path, string fitMode = "Cover")
    {
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path)) return;

        try
        {
            string stored = MasterHub.Avalonia.Services.MediaPaths.ToStore(path);   // copied into the media store (T-09)
            if (!string.Equals(PanoramicWallpaperPath, stored, StringComparison.OrdinalIgnoreCase))
            {
                // a new picture starts in the middle, at the size that fits
                PanoramicWallpaperScale = 100;
                PanoramicWallpaperOffsetX = 0;
                PanoramicWallpaperOffsetY = 0;
            }

            LoadScene(DeckWallpaperMode.PanoramicDeck, null);   // the wallpaper takes the place of a scene
            WallpaperMode = DeckWallpaperMode.PanoramicDeck;
            PanoramicWallpaperPath = stored;
            PanoramicWallpaperFitMode = fitMode;
            SavePanoramaToProfile();
            SyncPanoramicWallpaperStateToKeys();
            RestartPanorama();
            ApplySceneLights();
            UpdateMonitoringDemand();   // a scene that followed something is gone
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Drawing the wallpaper failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Zoom and move of the whole wallpaper (from the sliders). The keys on screen follow at once; the profile and the keypad are updated a moment
    /// after the last change, so dragging a slider stays smooth.
    /// </summary>
    public void ApplyPanoramicTransform(int scale, int offsetX, int offsetY)
    {
        scale = Math.Clamp(scale, 20, 400);
        offsetX = Math.Clamp(offsetX, -100, 100);
        offsetY = Math.Clamp(offsetY, -100, 100);
        if (scale == PanoramicWallpaperScale && offsetX == PanoramicWallpaperOffsetX && offsetY == PanoramicWallpaperOffsetY) return;

        PanoramicWallpaperScale = scale;
        PanoramicWallpaperOffsetX = offsetX;
        PanoramicWallpaperOffsetY = offsetY;
        if (!IsPanoramicWallpaperActive) return;

        _panoramaAdjusting = true;
        _panoramaVersion++;   // frames and pictures still on their way show the old framing
        PreviewPanorama();

        _panoramaTransformTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _panoramaTransformTimer.Tick -= OnPanoramaTransformSettled;
        _panoramaTransformTimer.Tick += OnPanoramaTransformSettled;
        _panoramaTransformTimer.Stop();
        _panoramaTransformTimer.Start();
    }

    internal void OnPanoramaTransformSettled(object? sender, EventArgs e)
    {
        _panoramaTransformTimer?.Stop();
        SavePanoramaToProfile();
        SyncPanoramicWallpaperStateToKeys();   // the sliders of every other key show the new values too
        RestartPanorama(inBackground: true);
    }

    private void SavePanoramaToProfile()
    {
        var profile = _profileService.GetActiveProfile();
        if (profile == null) return;

        profile.WallpaperMode = SavedWallpaperMode;
        profile.PanoramicWallpaperPath = PanoramicWallpaperPath;
        profile.PanoramicWallpaperFitMode = PanoramicWallpaperFitMode;
        profile.PanoramicWallpaperScale = PanoramicWallpaperScale;
        profile.PanoramicWallpaperOffsetX = PanoramicWallpaperOffsetX;
        profile.PanoramicWallpaperOffsetY = PanoramicWallpaperOffsetY;
        profile.Scene = SavedScene;

        EnsurePagesInitialized(profile);
        if (CurrentPageIndex >= 0 && CurrentPageIndex < profile.Pages.Count)
        {
            var page = profile.Pages[CurrentPageIndex];
            page.WallpaperMode = SavedWallpaperMode;
            page.PanoramicWallpaperPath = PanoramicWallpaperPath;
            page.PanoramicWallpaperFitMode = PanoramicWallpaperFitMode;
            page.PanoramicWallpaperScale = PanoramicWallpaperScale;
            page.PanoramicWallpaperOffsetX = PanoramicWallpaperOffsetX;
            page.PanoramicWallpaperOffsetY = PanoramicWallpaperOffsetY;
            page.Scene = SavedScene;
        }

        _profileService.SaveProfile(profile);
    }

    public void ClearPanoramicWallpaper()
    {
        LoadScene(DeckWallpaperMode.PerKey, null);
        WallpaperMode = DeckWallpaperMode.PerKey;
        PanoramicWallpaperPath = null;
        PanoramicWallpaperScale = 100;
        PanoramicWallpaperOffsetX = 0;
        PanoramicWallpaperOffsetY = 0;
        SavePanoramaToProfile();
        SyncPanoramicWallpaperStateToKeys();
        StopPanorama();
        BlankPanelAfterWallpaper();   // the gaps between the keys still show the last wallpaper frame
        UpdateMonitoringDemand();

        for (int i = 0; i < Keys.Count; i++)
        {
            RenderKeyVisual(Keys[i], sendToHardware: true);
        }
    }

    /// <summary>(Re)starts the wallpaper with the current file, fit, zoom and move. The overlays of the keys are drawn first, so the first picture already has them.</summary>
    internal void RestartPanorama(bool inBackground = false)
    {
        if (!IsPanoramicWallpaperActive || string.IsNullOrWhiteSpace(PanoramicWallpaperPath) || !System.IO.File.Exists(PanoramicWallpaperPath))
        {
            StopPanorama();
            return;
        }

        var panorama = _panorama ??= CreatePanorama();
        string path = PanoramicWallpaperPath!;
        string fit = PanoramicWallpaperFitMode;
        int scale = PanoramicWallpaperScale, x = PanoramicWallpaperOffsetX, y = PanoramicWallpaperOffsetY;
        bool portrait = IsPortraitLayout;
        int version = ++_panoramaVersion;
        PreparePanoramaPreview(path);

        void Show(IReadOnlyList<byte[]> frames)
        {
            if (version != _panoramaVersion || _disposed) return;
            _panelHoldsWallpaper = true;
            _panoramaAdjusting = false;
            for (int i = 0; i < Keys.Count; i++) RenderKeyVisual(Keys[i], sendToHardware: false);   // the overlays
            panorama.SetSource(frames, PanoramaFps, portrait);
        }

        if (!inBackground && !PanoramaMedia.IsMoving(path))
        {
            Show(PanoramaMedia.ExtractFrames(path, fit, scale, x, y, portrait: portrait));   // a still picture is quick
            return;
        }

        // a GIF or a video takes a moment to decode, and after a drag nothing should stall: not on the UI thread
        Task.Run(() => PanoramaMedia.ExtractFrames(path, fit, scale, x, y, portrait: portrait)).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => Show(t.Result));
        }, TaskScheduler.Default);
    }

    private PanoramaDeck CreatePanorama() => new(
        jpeg => _deviceService.SetPanoramicWallpaper(jpeg),
        (key, jpeg) =>
        {
            if (_isUiSuspended || _panoramaAdjusting) return;
            int version = _panoramaVersion;
            Dispatcher.UIThread.Post(() =>
            {
                if (version == _panoramaVersion && !_panoramaAdjusting && key < Keys.Count && IsPanelComposed) Keys[key].SetRenderedJpeg(jpeg);
            });
        },
        isWatched: () => !_isUiSuspended || _deviceService.IsKeypadConnected,
        wantsPreview: () => !_isUiSuspended);

    /// <summary>
    /// What a key puts on the wallpaper: nothing for an empty key (the wallpaper shows through), its own picture when it has one (that replaces its
    /// piece of the wallpaper), otherwise only its text and icon on a transparent picture.
    /// </summary>
    private byte[]? PanoramaOverlayFor(KeyItemViewModel key, byte[] opaqueJpeg, Func<byte[]> renderCustom)
    {
        if (key.AssignedAction == DeckActionType.StreamDeckPluginAction || key.HasCustomImage || key.CurrentStateStep?.ImagePath != null) return opaqueJpeg;

        bool hasText = !string.IsNullOrWhiteSpace(key.CustomTitle) || !string.IsNullOrWhiteSpace(key.CustomSubtitle) ||
                       key.AppliedLook.Title != null || key.AppliedLook.Subtitle != null || key.TimerTitleOverride != null;
        if (!key.HasAction && !hasText && !key.HasKeyStyle) return null;

        return WithTimerMarks(ButtonImageRenderer.RenderOverlayPng(renderCustom), key);
    }

    private void OnStandbyForPanorama(bool standby)
    {
        _panorama?.SetPaused(standby);
        if (!standby) _panorama?.Refresh();   // the screen was blanked: the wallpaper goes out again
    }

    /// <summary>True while the panel shows a wallpaper frame: the whole 480 x 272 panel, not only the key windows.</summary>
    private bool _panelHoldsWallpaper;

    /// <summary>
    /// A wallpaper is one picture for the whole panel, but a key picture only covers its own window, so after the wallpaper the margins around
    /// the keys would keep showing it. One black panel picture clears them; the key pictures are sent over it.
    /// </summary>
    private void BlankPanelAfterWallpaper()
    {
        if (!_panelHoldsWallpaper) return;
        _panelHoldsWallpaper = false;

        try { _deviceService.SetPanoramicWallpaper(ButtonImageRenderer.GetBlankPanoramicJpeg()); }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write($"[Wallpaper] panel not cleared: {ex.GetType().Name}"); }
    }

    private void StopPanorama()
    {
        _panoramaVersion++;   // a decode that is still running is dropped
        _panoramaAdjusting = false;
        _panorama?.Stop();
        _panoramaPreview?.Clear();
    }

    private void DisposePanorama()
    {
        _trialClock?.Stop();
        DisposeSceneInputs();
        _panoramaTransformTimer?.Stop();
        _panorama?.Dispose();
        _panorama = null;
        _panoramaPreview?.Dispose();
        _panoramaPreview = null;
    }
}
