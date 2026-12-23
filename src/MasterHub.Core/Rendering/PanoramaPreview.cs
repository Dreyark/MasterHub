using System;
using System.IO;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// The wallpaper while its zoom or position is being dragged. The file is read once (a GIF or a video: its first picture) and every change is
/// drawn from that copy in memory, with no disk access and no JPEG in between, so the screen keeps up with the slider.
/// </summary>
public sealed class PanoramaPreview : IDisposable
{
    /// <summary>The longest side of the copy: four times the panel's width, so 400 % zoom still has its detail.</summary>
    internal const int MaxSourceSide = ButtonImageRenderer.PanelWidth * 4;

    private readonly object _lock = new();
    private string? _key;
    private SKImage? _source;
    private bool _video;
    private SKBitmap? _panel;
    private bool _portrait;
    private bool _disposed;

    /// <summary>Reads the file, unless it is already in memory. Safe to call from any thread.</summary>
    public bool Load(string? path)
    {
        lock (_lock)
        {
            if (_disposed || string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;

            string key = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}";
            if (key == _key) return _source != null;

            _source?.Dispose();
            _source = null;
            _key = key;   // an unreadable file is not read again on every step of a drag

            try
            {
                _video = MediaValidationService.IsVideoFile(path);
                using var bitmap = _video ? FirstVideoFrame(path) : SKBitmap.Decode(path);
                if (bitmap != null) _source = ToImage(bitmap);
            }
            catch
            {
                _source = null;
            }

            return _source != null;
        }
    }

    /// <summary>
    /// The 480 × 272 picture (272 × 480 on an upright deck) with the given fit, zoom and move and the overlays of <paramref name="deck"/>, or
    /// <c>null</c> when the file cannot be read.
    /// The bitmap belongs to this object and is drawn over by the next call.
    /// </summary>
    public SKBitmap? Render(string? path, string fitMode, int scale, int offsetX, int offsetY, PanoramaDeck? deck, bool portrait = false)
    {
        lock (_lock)
        {
            if (!Load(path) || _source == null) return null;

            if (_panel == null || _portrait != portrait)
            {
                _panel?.Dispose();
                _portrait = portrait;
                var (width, height) = ButtonImageRenderer.PanelViewSize(portrait);
                _panel = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            }
            using var canvas = new SKCanvas(_panel);
            canvas.Clear(SKColors.Black);

            var bounds = new SKRect(0, 0, _panel.Width, _panel.Height);
            var rect = ButtonImageRenderer.TransformedRect(_source.Width, _source.Height, bounds, fitMode, scale, offsetX, offsetY, travelCoversDest: !_video);
            using (var paint = new SKPaint { IsAntialias = true })
                canvas.DrawImage(_source, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);

            deck?.DrawOverlays(canvas, portrait);
            canvas.Flush();
            return _panel;
        }
    }

    /// <summary>Forgets the file (the wallpaper was removed).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            _source?.Dispose();
            _source = null;
            _key = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            Clear();
            _disposed = true;
            _panel?.Dispose();
            _panel = null;
        }
    }

    private static SKBitmap? FirstVideoFrame(string path)
    {
        var frames = MediaFoundationVideoDecoder.ExtractVideoFrames(path, 1, "Stretch", targetWidth: 0, targetHeight: 0);
        return frames.Count == 0 ? null : SKBitmap.Decode(frames[0]);
    }

    private static SKImage ToImage(SKBitmap bitmap)
    {
        int longest = Math.Max(bitmap.Width, bitmap.Height);
        if (longest <= MaxSourceSide) return SKImage.FromBitmap(bitmap);

        var size = new SKImageInfo(
            Math.Max(1, (int)((long)bitmap.Width * MaxSourceSide / longest)),
            Math.Max(1, (int)((long)bitmap.Height * MaxSourceSide / longest)),
            SKColorType.Rgba8888, SKAlphaType.Premul);
        using var smaller = bitmap.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return SKImage.FromBitmap(smaller ?? bitmap);
    }
}
