using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiaSharp;

namespace MasterHub.Core.Rendering;

/// <summary>
/// Writes a looping GIF (SkiaSharp can read one but not write one). One palette for all frames: the colours as they are when
/// there are 256 at most (flat icons), otherwise the 256 most used after rounding, and the rest mapped to the nearest.
/// </summary>
public static class GifWriter
{
    private const int ClearCode = 256, EndCode = 257, MaxCodes = 4096;

    /// <param name="frames">Opaque frames of one size.</param>
    /// <param name="delayHundredths">How long each frame stays, in 1/100 s.</param>
    public static byte[] Write(IReadOnlyList<SKBitmap> frames, int delayHundredths)
    {
        if (frames.Count == 0) throw new ArgumentException("a GIF needs a frame", nameof(frames));
        int width = frames[0].Width, height = frames[0].Height;
        var pixels = frames.Select(f => f.Pixels).ToList();
        var (palette, indexOf) = Palette(pixels);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("GIF89a"u8);
        writer.Write((ushort)width);
        writer.Write((ushort)height);
        writer.Write(new byte[] { 0xF7, 0, 0 });   // one global palette of 256 colours
        for (int i = 0; i < 256; i++)
        {
            int rgb = i < palette.Count ? palette[i] : 0;
            writer.Write(new[] { (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb });
        }
        writer.Write(new byte[] { 0x21, 0xFF, 0x0B });
        writer.Write("NETSCAPE2.0"u8);
        writer.Write(new byte[] { 0x03, 0x01, 0, 0, 0 });   // repeat forever

        foreach (var frame in pixels)
        {
            writer.Write(new byte[] { 0x21, 0xF9, 0x04, 0x04 });
            writer.Write((ushort)delayHundredths);
            writer.Write(new byte[] { 0, 0 });
            writer.Write((byte)0x2C);
            writer.Write(0);   // left, top
            writer.Write((ushort)width);
            writer.Write((ushort)height);
            writer.Write((byte)0);
            WriteImage(writer, frame.Select(c => indexOf(Rgb(c))).ToArray());
        }

        writer.Write((byte)0x3B);
        writer.Flush();
        return stream.ToArray();
    }

    private static int Rgb(SKColor c) => (c.Red << 16) | (c.Green << 8) | c.Blue;

    private static (List<int> Palette, Func<int, byte> IndexOf) Palette(List<SKColor[]> frames)
    {
        var counts = new Dictionary<int, int>();
        foreach (var frame in frames)
            foreach (var color in frame)
                counts[Rgb(color)] = counts.GetValueOrDefault(Rgb(color)) + 1;

        var palette = counts.Count <= 256
            ? counts.Keys.ToList()
            : counts.GroupBy(c => c.Key & 0xF8F8F8).OrderByDescending(g => g.Sum(c => c.Value)).Take(256)
                .Select(g => g.MaxBy(c => c.Value).Key).ToList();

        var known = palette.Select((rgb, i) => (rgb, i)).ToDictionary(p => p.rgb, p => (byte)p.i);
        byte IndexOf(int rgb)
        {
            if (known.TryGetValue(rgb, out byte index)) return index;
            int best = 0, bestDistance = int.MaxValue;
            for (int i = 0; i < palette.Count; i++)
            {
                int r = ((palette[i] >> 16) & 255) - ((rgb >> 16) & 255);
                int g = ((palette[i] >> 8) & 255) - ((rgb >> 8) & 255);
                int b = (palette[i] & 255) - (rgb & 255);
                int distance = r * r + g * g + b * b;
                if (distance < bestDistance) (best, bestDistance) = (i, distance);
            }
            return known[rgb] = (byte)best;
        }

        return (palette, IndexOf);
    }

    /// <summary>The LZW data of one frame, in blocks of at most 255 bytes.</summary>
    private static void WriteImage(BinaryWriter writer, byte[] indexes)
    {
        writer.Write((byte)8);
        var block = new List<byte>(255);
        int bits = 0, bitCount = 0, codeSize = 9, next = EndCode + 1;
        var table = new Dictionary<int, int>();

        void Flush()
        {
            if (block.Count == 0) return;
            writer.Write((byte)block.Count);
            writer.Write(block.ToArray());
            block.Clear();
        }

        void Emit(int code)
        {
            bits |= code << bitCount;
            bitCount += codeSize;
            while (bitCount >= 8)
            {
                block.Add((byte)bits);
                bits >>= 8;
                bitCount -= 8;
                if (block.Count == 255) Flush();
            }
        }

        Emit(ClearCode);
        int prefix = indexes[0];
        for (int i = 1; i < indexes.Length; i++)
        {
            int key = (prefix << 8) | indexes[i];
            if (table.TryGetValue(key, out int code))
            {
                prefix = code;
                continue;
            }

            Emit(prefix);
            if (next == MaxCodes - 1)
            {
                Emit(ClearCode);
                table.Clear();
                (codeSize, next) = (9, EndCode + 1);
            }
            else
            {
                if (next == 1 << codeSize) codeSize++;
                table[key] = next++;
            }
            prefix = indexes[i];
        }

        Emit(prefix);
        Emit(EndCode);
        if (bitCount > 0) block.Add((byte)bits);
        Flush();
        writer.Write((byte)0);
    }
}
