using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MasterHub.Core.Profiles.Packages;

namespace MasterHub.Core.Rendering.Icons;

/// <summary>One picture of an imported pack; <see cref="Path"/> is our copy on this PC.</summary>
public sealed record PackIcon(string Name, IReadOnlyList<string> Tags, string Path);

public sealed record IconPack(string Id, string Name, string Author, IReadOnlyList<PackIcon> Icons);

public enum IconPackProblem { NotAPack, NoPictures, TooLarge }

public sealed class IconPackException : Exception
{
    public IconPackException(IconPackProblem problem) : base(problem.ToString()) => Problem = problem;

    public IconPackProblem Problem { get; }
}

/// <summary>
/// Icon packs in the Stream Deck format (T-21b): <c>manifest.json</c>, <c>icons.json</c> and an <c>icons</c> folder, packed as one
/// <c>.streamDeckIconPack</c> (a zip). Only the pictures the list names are copied, under names of our own, so nothing in the
/// archive decides where a file lands; each one has to be the kind of picture its name says (and an SVG without scripts).
/// </summary>
public sealed class IconPackStore
{
    public const int MaxIcons = 5000;
    public const long MaxIconBytes = 4L * 1024 * 1024;
    public const long MaxPackBytes = 200L * 1024 * 1024;
    private const long MaxListBytes = 5L * 1024 * 1024;

    private sealed record StoredIcon(string File, string Name, string[] Tags);

    private sealed record StoredPack(string Name, string Author, List<StoredIcon> Icons);

    private readonly string _root;

    public IconPackStore(string? baseDirectory = null) => _root = Path.Combine(
        baseDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MasterHub"), "iconpacks");

    /// <summary>The imported packs, by name. A damaged one is left out.</summary>
    public IReadOnlyList<IconPack> All()
    {
        if (!Directory.Exists(_root)) return Array.Empty<IconPack>();
        return Directory.GetDirectories(_root)
            .Where(d => !d.EndsWith(".tmp", StringComparison.Ordinal))
            .Select(Load)
            .OfType<IconPack>()
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public void Remove(string id)
    {
        if (id.Length == 0 || !id.All(Uri.IsHexDigit)) return;   // an id is ours; nothing else is ever deleted
        string dir = Path.Combine(_root, id);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    /// <summary>Copies a pack into the app's data. The same pack (name and author) imported again replaces the earlier one.</summary>
    public IconPack Import(string packageFile)
    {
        try
        {
            using var zip = ZipFile.OpenRead(packageFile);
            var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zip.Entries) entries.TryAdd(e.FullName.Replace('\\', '/'), e);

            // at the root, or inside the one folder the pack was packed in
            string? list = entries.Keys
                .Where(k => k.Equals("icons.json", StringComparison.OrdinalIgnoreCase) || k.EndsWith("/icons.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(k => k.Length).FirstOrDefault();
            if (list == null) throw new IconPackException(IconPackProblem.NotAPack);
            string prefix = list[..^"icons.json".Length];

            string name = "", author = "";
            if (entries.TryGetValue(prefix + "manifest.json", out var manifest))
            {
                using var doc = JsonDocument.Parse(ReadAll(manifest, MaxListBytes));
                name = Text(doc.RootElement, "Name");
                author = Text(doc.RootElement, "Author");
            }
            if (name.Length == 0) name = Path.GetFileNameWithoutExtension(packageFile);

            string id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name + "\n" + author)))[..16].ToLowerInvariant();
            string target = Path.Combine(_root, id);
            string staging = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(staging);
            try
            {
                var icons = CopyPictures(entries, prefix, ReadAll(entries[list], MaxListBytes), staging);
                if (icons.Count == 0) throw new IconPackException(IconPackProblem.NoPictures);
                File.WriteAllText(Path.Combine(staging, "pack.json"), JsonSerializer.Serialize(new StoredPack(name, author, icons)));

                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Directory.Move(staging, target);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            }
            return Load(target) ?? throw new IconPackException(IconPackProblem.NotAPack);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            throw new IconPackException(IconPackProblem.NotAPack);
        }
    }

    private static List<StoredIcon> CopyPictures(Dictionary<string, ZipArchiveEntry> entries, string prefix, byte[] listJson, string staging)
    {
        using var doc = JsonDocument.Parse(listJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new IconPackException(IconPackProblem.NotAPack);

        var icons = new List<StoredIcon>();
        long total = 0;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (icons.Count >= MaxIcons) break;
            if (item.ValueKind != JsonValueKind.Object) continue;

            string relative = Text(item, "path", 260).Replace('\\', '/').TrimStart('/');
            if (!entries.TryGetValue(prefix + "icons/" + relative, out var entry)) continue;
            string extension = MediaStore.NormalizeExtension(Path.GetExtension(relative));
            if (!MediaStore.PackableExtensions.Contains(extension) || entry.Length > MaxIconBytes) continue;

            byte[] bytes = ReadAll(entry, MaxIconBytes);
            if (!ProfilePackageService.LooksLikePicture(bytes, extension)) continue;
            total += bytes.Length;
            if (total > MaxPackBytes) throw new IconPackException(IconPackProblem.TooLarge);

            string file = icons.Count.ToString("D5") + extension;
            File.WriteAllBytes(Path.Combine(staging, file), bytes);

            string name = Text(item, "name");
            var tags = item.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array
                ? t.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Take(20).Select(x => Clip(x.GetString(), 40)).ToArray()
                : Array.Empty<string>();
            icons.Add(new StoredIcon(file, name.Length > 0 ? name : Clip(Path.GetFileNameWithoutExtension(relative), 80), tags));
        }
        return icons;
    }

    private static IconPack? Load(string dir)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<StoredPack>(File.ReadAllText(Path.Combine(dir, "pack.json")));
            if (stored?.Icons == null) return null;
            var icons = stored.Icons
                .Where(i => i.File == Path.GetFileName(i.File))
                .Select(i => new PackIcon(i.Name, i.Tags, Path.Combine(dir, i.File)))
                .ToList();
            return new IconPack(Path.GetFileName(dir), stored.Name, stored.Author, icons);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // the size in the archive's header is a claim; what is actually unpacked is counted
    private static byte[] ReadAll(ZipArchiveEntry entry, long max)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > max) throw new IconPackException(IconPackProblem.TooLarge);
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static string Text(JsonElement element, string name, int max = 80) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? Clip(value.GetString(), max)
            : "";

    private static string Clip(string? text, int max)
    {
        string trimmed = text?.Trim() ?? "";
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }
}
