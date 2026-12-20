using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using SkiaSharp;

namespace MasterHub.Core.Rendering.Icons;

/// <summary>A key to be saved as a picture: the name people read, words to find it by, and the picture the deck shows.</summary>
public sealed record KeyPicture(string Name, IReadOnlyList<string> Tags, byte[] Image);

/// <summary>
/// Saves keys as pictures (T-21b): one as a PNG, several as an icon pack in the layout <see cref="IconPackStore"/> reads. Only
/// pictures, labels and action names are written: no parameter, path or address of a key.
/// </summary>
public static class IconPackWriter
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void SavePng(string path, byte[] picture) => Replace(path, stream => stream.Write(ToPng(picture)));

    public static void SavePack(string path, string name, IReadOnlyList<KeyPicture> keys)
    {
        if (keys.Count == 0) throw new ArgumentException("a pack needs at least one picture", nameof(keys));

        // made before the file is touched: a picture that cannot be read leaves nothing behind
        var files = keys.Select((key, i) => (File: $"{i + 1:D2}-{Slug(key.Name, "key")}.png", Key: key, Png: ToPng(key.Image))).ToList();
        string folder = $"masterhub.{Slug(name, "pack")}.sdIconPack/";

        Replace(path, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            void Add(string entry, byte[] bytes)
            {
                using var target = zip.CreateEntry(folder + entry).Open();
                target.Write(bytes);
            }

            Add("manifest.json", JsonSerializer.SerializeToUtf8Bytes(new
            {
                Name = name,
                Version = "1.0",
                Description = "Made with MasterHub",
                Author = "",
                Icon = "icon.png"
            }, Json));
            Add("icons.json", JsonSerializer.SerializeToUtf8Bytes(files.Select(f => new { path = f.File, name = f.Key.Name, tags = f.Key.Tags }), Json));
            Add("icon.png", files[0].Png);
            foreach (var f in files) Add("icons/" + f.File, f.Png);
        });
    }

    /// <summary>A part of a file name: plain letters and digits, the rest becomes dashes.</summary>
    public static string Slug(string? text, string fallback)
    {
        var plain = (text ?? "").ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        string slug = string.Join('-', new string(plain).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length > 40) slug = slug[..40].TrimEnd('-');
        return slug.Length > 0 ? slug : fallback;
    }

    private static byte[] ToPng(byte[] picture)
    {
        using var source = SKData.CreateCopy(picture);
        using var codec = SKCodec.Create(source);   // null for what is not a picture, where SKBitmap.Decode throws
        using var bitmap = (codec == null ? null : SKBitmap.Decode(codec)) ?? throw new InvalidDataException("the key has no readable picture");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // an earlier file of that name is replaced only once the new one is complete
    private static void Replace(string path, Action<Stream> write)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Create(temp)) write(stream);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
