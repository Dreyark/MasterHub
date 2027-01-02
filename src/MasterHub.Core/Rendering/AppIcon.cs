using System;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// The program's icon (W-01): one drawing for the window, the tray and the <c>.ico</c> file of the two programs. The file is made from
/// this code by <see cref="WriteIco"/>; <c>AppIconTests</c> checks that it still belongs to it.
/// </summary>
public static class AppIcon
{
    /// <summary>The sizes Windows asks for: title bar, taskbar, desktop and large tiles, also at 125–200 %.</summary>
    public static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };

    /// <summary>Below this size the frame and the letter are drawn stronger, or the "M" cannot be read.</summary>
    private const int SmallSize = 24;

    private static readonly SKColor Frame = SKColor.Parse("#5E81F4");
    private static readonly SKColor Inside = SKColor.Parse("#1A1C23");

    public static SKBitmap Draw(int size)
    {
        bool small = size <= SmallSize;
        var bitmap = new SKBitmap(size, size, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        float margin = small ? 0 : size * 2f / 64f, border = small ? Math.Max(1f, size / 16f) : size * 4f / 64f, corner = size * 14f / 64f;
        using var paint = new SKPaint { IsAntialias = true, Color = Frame };
        canvas.DrawRoundRect(new SKRect(margin, margin, size - margin, size - margin), corner, corner, paint);
        paint.Color = Inside;
        float inset = margin + border;
        canvas.DrawRoundRect(new SKRect(inset, inset, size - inset, size - inset), corner - border, corner - border, paint);

        // the letter is a shape, not a font: the same on every PC, and its strokes can sit on whole pixels
        paint.Color = small ? SKColor.Parse("#C9D8F0") : SKColor.Parse("#81A1C1");
        float width = small ? MathF.Round(size * 0.56f) : size * 0.42f, height = small ? MathF.Round(size * 0.50f) : size * 0.36f;
        float stem = small ? MathF.Max(2f, MathF.Round(size * 0.125f)) : size * 0.085f;
        float left = MathF.Round((size - width) / 2f), top = MathF.Round((size - height) / 2f);
        canvas.DrawRect(left, top, stem, height, paint);
        canvas.DrawRect(left + width - stem, top, stem, height, paint);

        using var builder = new SKPathBuilder();
        float middle = left + width / 2f, tip = top + height * (small ? 0.75f : 0.72f), thick = stem * 1.45f;
        builder.MoveTo(left, top);
        builder.LineTo(left + stem, top);
        builder.LineTo(middle, tip - thick);
        builder.LineTo(left + width - stem, top);
        builder.LineTo(left + width, top);
        builder.LineTo(middle, tip + thick * 0.35f);
        builder.Close();
        using var valley = builder.Detach();
        canvas.DrawPath(valley, paint);
        return bitmap;
    }

    public static byte[] Png(int size)
    {
        using var bitmap = Draw(size);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>Writes the icon file: plain bitmaps for the small sizes, which every reader knows, and a PNG for 256 px.</summary>
    public static void WriteIco(Stream target)
    {
        var pictures = Sizes.Select(size => size >= 256 ? Png(size) : Dib(size)).ToArray();
        using var writer = new BinaryWriter(target, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)Sizes.Length);

        int offset = 6 + 16 * Sizes.Length;
        for (int i = 0; i < Sizes.Length; i++)
        {
            byte side = (byte)(Sizes[i] >= 256 ? 0 : Sizes[i]);   // 0 stands for 256
            writer.Write(side);
            writer.Write(side);
            writer.Write((short)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(pictures[i].Length);
            writer.Write(offset);
            offset += pictures[i].Length;
        }
        foreach (var picture in pictures) writer.Write(picture);
    }

    /// <summary>A 32-bit bitmap as icons store it: bottom row first, straight alpha, and an (empty) mask that counts into the height.</summary>
    private static byte[] Dib(int size)
    {
        using var bitmap = Draw(size);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40);
        writer.Write(size);
        writer.Write(size * 2);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(0);
        writer.Write(size * size * 4);
        for (int i = 0; i < 4; i++) writer.Write(0);

        for (int y = size - 1; y >= 0; y--)
            for (int x = 0; x < size; x++)
            {
                var c = bitmap.GetPixel(x, y);   // straight alpha
                writer.Write(c.Blue);
                writer.Write(c.Green);
                writer.Write(c.Red);
                writer.Write(c.Alpha);
            }
        writer.Write(new byte[(size + 31) / 32 * 4 * size]);
        writer.Flush();
        return stream.ToArray();
    }
}
