using System.IO.Compression;
using System.Text;
using MasterHub.Core.Rendering.Icons;
using SkiaSharp;

namespace MasterHub.Tests;

/// <summary>Importing Stream Deck icon packs (T-21b): only the listed pictures, under our names, and nothing that is not a picture.</summary>
public sealed class IconPackTests : IDisposable
{
    private const string Svg = "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><rect width='10' height='10'/></svg>";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_packs_" + Guid.NewGuid().ToString("N"));

    public IconPackTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(8, 8);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private string Pack(string list, params (string Name, byte[] Bytes)[] files)
    {
        string path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".streamDeckIconPack");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, byte[] bytes)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(bytes);
        }
        Add("com.test.sdIconPack/manifest.json", Encoding.UTF8.GetBytes("""{ "Name": "Test pack", "Author": "Someone" }"""));
        Add("com.test.sdIconPack/icons.json", Encoding.UTF8.GetBytes(list));
        foreach (var (name, bytes) in files) Add(name, bytes);
        return path;
    }

    private IconPackStore Store() => new(Path.Combine(_dir, "data"));

    [Fact]
    public void ListedPictures_AreCopied_UnderNamesOfOurOwn()
    {
        string pack = Pack("""[ { "path": "a.png", "name": "Train", "tags": ["travel"] }, { "path": "sub/b.svg", "name": "Box", "tags": [] } ]""",
            ("com.test.sdIconPack/icons/a.png", Png()), ("com.test.sdIconPack/icons/sub/b.svg", Encoding.UTF8.GetBytes(Svg)),
            ("com.test.sdIconPack/icons/unlisted.png", Png()));

        var imported = Store().Import(pack);
        var again = Store().Import(pack);   // replaces, does not double

        Assert.Equal(("Test pack", "Someone"), (imported.Name, imported.Author));
        Assert.Equal(new[] { "Train", "Box" }, imported.Icons.Select(i => i.Name).ToArray());
        Assert.Equal(new[] { "travel" }, imported.Icons[0].Tags);
        Assert.All(imported.Icons, i => Assert.True(File.Exists(i.Path)));
        Assert.Equal(again.Id, Assert.Single(Store().All()).Id);

        Store().Remove(imported.Id);
        Assert.Empty(Store().All());
    }

    [Fact]
    public void WhatIsNotAPicture_IsLeftOut_AndNothingLandsOutsideThePack()
    {
        string pack = Pack("""
            [ { "path": "../../escape.png", "name": "a" }, { "path": "fake.png", "name": "b" },
              { "path": "bad.svg", "name": "c" }, { "path": "run.exe", "name": "d" }, { "path": "ok.png", "name": "e" } ]
            """,
            ("com.test.sdIconPack/icons/../../escape.png", Png()),
            ("com.test.sdIconPack/icons/fake.png", Encoding.ASCII.GetBytes("MZ not a picture")),
            ("com.test.sdIconPack/icons/bad.svg", Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>x()</script></svg>")),
            ("com.test.sdIconPack/icons/run.exe", Encoding.ASCII.GetBytes("MZ")),
            ("com.test.sdIconPack/icons/ok.png", Png()));

        var imported = Store().Import(pack);

        // the escaping entry is only read, never written where its path says
        Assert.All(imported.Icons, i => Assert.StartsWith(Path.Combine(_dir, "data", "iconpacks", imported.Id), i.Path));
        Assert.DoesNotContain(imported.Icons, i => i.Name is "b" or "c" or "d");
        Assert.Contains(imported.Icons, i => i.Name == "e");
        Assert.False(File.Exists(Path.Combine(_dir, "data", "escape.png")));
    }

    [Theory]
    [InlineData("""[]""", IconPackProblem.NoPictures)]
    [InlineData("""{ "not": "a list" }""", IconPackProblem.NotAPack)]
    [InlineData("nonsense", IconPackProblem.NotAPack)]
    public void ABadList_IsRefused_AndLeavesNothing(string list, IconPackProblem problem)
    {
        var ex = Assert.Throws<IconPackException>(() => Store().Import(Pack(list)));

        Assert.Equal(problem, ex.Problem);
        Assert.Empty(Store().All());
    }

    [Fact]
    public void ASavedPack_CanBeImportedAgain()
    {
        string path = Path.Combine(_dir, "mine.streamDeckIconPack");
        File.WriteAllText(path, "an older file");

        IconPackWriter.SavePack(path, "Nagrywanie: 1/2", new[]
        {
            new KeyPicture("Wycisz ../\\ mikrofon", new[] { "MicMute" }, Png()),
            new KeyPicture("ミュート", new[] { "MasterMute" }, Png())
        });

        var pack = Store().Import(path);
        Assert.Equal("Nagrywanie: 1/2", pack.Name);
        Assert.Equal(new[] { "Wycisz ../\\ mikrofon", "ミュート" }, pack.Icons.Select(i => i.Name).ToArray());
        Assert.Equal(new[] { "MicMute" }, pack.Icons[0].Tags);
        using (var zip = ZipFile.OpenRead(path))
        {
            Assert.Contains(zip.Entries, e => e.FullName == "masterhub.nagrywanie-1-2.sdIconPack/icons/01-wycisz-mikrofon.png");
            Assert.Contains(zip.Entries, e => e.FullName == "masterhub.nagrywanie-1-2.sdIconPack/icons/02-key.png");
        }
        Assert.Equal(new[] { path }, Directory.GetFiles(_dir));   // no temporary file is left
    }

    [Fact]
    public void APictureThatCannotBeRead_LeavesTheOldFileAlone()
    {
        string path = Path.Combine(_dir, "mine.png");
        File.WriteAllText(path, "old");

        Assert.Throws<InvalidDataException>(() => IconPackWriter.SavePng(path, Encoding.ASCII.GetBytes("no picture")));

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(_dir));
    }

    [Fact]
    public void AFileThatIsNotAZip_IsRefused()
    {
        string path = Path.Combine(_dir, "x.streamDeckIconPack");
        File.WriteAllText(path, "hello");

        Assert.Equal(IconPackProblem.NotAPack, Assert.Throws<IconPackException>(() => Store().Import(path)).Problem);
    }
}
