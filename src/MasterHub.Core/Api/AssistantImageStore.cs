using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Core.Api;

/// <summary>Why a picture was not taken; the message is told to whoever sent it.</summary>
public sealed class ImageRefusedException(string message) : Exception(message);

/// <summary>
/// The pictures and animations an assistant or a script makes for keys (T-26). What arrives is never a path: it is SVG text
/// or the bytes of a PNG/JPEG, which are drawn again here, so only a picture this app wrote ends up on disk. A key refers
/// to one by its id.
/// </summary>
public sealed partial class AssistantImageStore(string folder)
{
    public const int PictureSide = 144, AnimationSide = 72;
    public const int MaxSvgLength = 256 * 1024, MaxSourceBytes = 2 * 1024 * 1024, MaxSourceSide = 2048;
    public const int MaxFrames = 60, MaxFps = 10, PlayFps = 10, MaxPlayedFrames = 120;
    public const int MaxFiles = 500;
    public const long MaxFolderBytes = 50L * 1024 * 1024;

    public static string FolderIn(string baseDirectory) => Path.Combine(baseDirectory, "images", "assistant");

    [GeneratedRegex(@"^img-[0-9a-f]{16}\.(png|gif)$")]
    private static partial Regex IdRegex();

    /// <summary>The file of an id this store gave out; <c>null</c> for anything else, a path included.</summary>
    public string? PathOf(string? id)
    {
        if (id == null || !IdRegex().IsMatch(id)) return null;
        string path = Path.Combine(folder, id);
        return File.Exists(path) ? path : null;
    }

    public string AddPicture(string? source)
    {
        using var bitmap = Draw(source, PictureSide, "picture");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return Save(data.ToArray(), "png");
    }

    /// <summary>Frames shown at <paramref name="fps"/>; the deck plays ten a second, so each is repeated to fill its time.</summary>
    public string AddAnimation(IReadOnlyList<string>? frames, int fps)
    {
        if (frames == null || frames.Count < 2 || frames.Count > MaxFrames)
            throw new ImageRefusedException($"an animation takes 2 to {MaxFrames} frames");
        if (fps < 1 || fps > MaxFps) throw new ImageRefusedException($"fps must be 1 to {MaxFps}");

        int played = (int)Math.Round(frames.Count * (double)PlayFps / fps);
        if (played > MaxPlayedFrames) throw new ImageRefusedException($"the animation would run longer than {MaxPlayedFrames / PlayFps} seconds");

        var drawn = new List<SKBitmap>();
        try
        {
            for (int i = 0; i < frames.Count; i++)
            {
                using var picture = Draw(frames[i], AnimationSide, $"frame {i + 1}");
                var flat = new SKBitmap(AnimationSide, AnimationSide, SKColorType.Rgba8888, SKAlphaType.Opaque);
                using (var canvas = new SKCanvas(flat))
                {
                    canvas.Clear(SKColors.Black);
                    canvas.DrawBitmap(picture, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
                }
                drawn.Add(flat);
            }

            var timeline = Enumerable.Range(0, played).Select(t => drawn[Math.Min(drawn.Count - 1, t * fps / PlayFps)]).ToList();
            return Save(GifWriter.Write(timeline, 100 / PlayFps), "gif");
        }
        finally
        {
            drawn.ForEach(b => b.Dispose());
        }
    }

    /// <summary>One source (SVG text or base64 PNG/JPEG) drawn into a transparent square, whole and centred.</summary>
    private static SKBitmap Draw(string? source, int side, string what)
    {
        string text = source?.Trim() ?? "";
        if (text.Length == 0) throw new ImageRefusedException($"the {what} is empty");

        if (text.StartsWith('<'))
        {
            if (text.Length > MaxSvgLength) throw new ImageRefusedException($"the {what}: an SVG may have {MaxSvgLength / 1024} KB at most");
            if (text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) || text.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase))
                throw new ImageRefusedException($"the {what}: DOCTYPE and ENTITY declarations are not accepted");
            return SvgRasterizer.RasterizeSvgText(text, side, side) ?? throw new ImageRefusedException($"the {what} is not a readable SVG");
        }

        int comma = text.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? text.IndexOf(',') : -1;
        if (comma >= 0) text = text[(comma + 1)..];
        if (text.Length > MaxSourceBytes / 3 * 4 + 8) throw new ImageRefusedException($"the {what} is larger than {MaxSourceBytes / 1024 / 1024} MB");

        byte[] bytes;
        try { bytes = Convert.FromBase64String(text); }
        catch (FormatException) { throw new ImageRefusedException($"the {what} is neither SVG text nor base64"); }

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
            throw new ImageRefusedException($"the {what} is not a PNG or JPEG");
        if (codec.Info.Width > MaxSourceSide || codec.Info.Height > MaxSourceSide)
            throw new ImageRefusedException($"the {what} is larger than {MaxSourceSide}x{MaxSourceSide}");

        using var decoded = SKBitmap.Decode(codec) ?? throw new ImageRefusedException($"the {what} could not be decoded");
        var square = new SKBitmap(new SKImageInfo(side, side, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(square);
        canvas.Clear(SKColors.Transparent);
        ButtonImageRenderer.DrawTransformedBitmap(canvas, decoded, new SKRect(0, 0, side, side), "Contain");
        return square;
    }

    private string Save(byte[] bytes, string extension)
    {
        string id = $"img-{Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant()}.{extension}";
        if (PathOf(id) != null) return id;   // the same picture again

        Directory.CreateDirectory(folder);
        var files = new DirectoryInfo(folder).GetFiles();
        if (files.Length >= MaxFiles || files.Sum(f => f.Length) + bytes.Length > MaxFolderBytes)
            throw new ImageRefusedException($"the folder of assistant pictures is full ({MaxFiles} files or {MaxFolderBytes / 1024 / 1024} MB)");

        File.WriteAllBytes(Path.Combine(folder, id), bytes);
        return id;
    }
}
