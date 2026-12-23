using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>The keys on screen follow the zoom and position sliders of the wallpaper at once; the keypad gets the picture when the slider rests.</summary>
public partial class CanvasViewModel
{
    private PanoramaPreview? _panoramaPreview;

    /// <summary>True from the first change of zoom or position until the wallpaper is redrawn: pictures with the old framing are not shown.</summary>
    private volatile bool _panoramaAdjusting;

    // reads the file ahead of the first drag, off the UI thread
    private void PreparePanoramaPreview(string path)
    {
        var preview = _panoramaPreview ??= new PanoramaPreview();
        Task.Run(() => preview.Load(path));
    }

    private void PreviewPanorama()
    {
        if (_isUiSuspended || _panorama == null) return;

        var panel = (_panoramaPreview ??= new PanoramaPreview()).Render(PanoramicWallpaperPath, PanoramicWallpaperFitMode,
            PanoramicWallpaperScale, PanoramicWallpaperOffsetX, PanoramicWallpaperOffsetY, _panorama, IsPortraitLayout);
        if (panel == null) return;

        for (int key = 0; key < Keys.Count && key < PanoramaDeck.Keys; key++)
        {
            Keys[key].SetPreviewBitmap(CutKey(panel, key, IsPortraitLayout));
        }
    }

    private static Bitmap CutKey(SKBitmap panel, int key, bool portrait)
    {
        var (x, y) = PanoramaDeck.KeyOrigin(key, portrait);
        IntPtr first = IntPtr.Add(panel.GetPixels(), y * panel.RowBytes + x * panel.BytesPerPixel);
        return new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Premul, first,
            new PixelSize(ButtonImageRenderer.ButtonWidth, ButtonImageRenderer.ButtonHeight), new Vector(96, 96), panel.RowBytes);
    }
}
