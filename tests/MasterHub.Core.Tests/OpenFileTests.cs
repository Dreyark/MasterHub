using MasterHub.Core.Profiles.Packages;
using MasterHub.Core.SystemControl;

namespace MasterHub.Tests;

/// <summary>Opening a package from Explorer (T-34 #23): which argument counts, and the hand-over to the running instance.</summary>
public sealed class OpenFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_open_" + Guid.NewGuid().ToString("N"));

    public OpenFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string FileNamed(string name)
    {
        string path = Path.Combine(_dir, name);
        File.WriteAllText(path, "x");
        return path;
    }

    [Fact]
    public void OnlyAnExistingPackage_IsTaken()
    {
        string package = FileNamed("My deck.mhdeck");
        string other = FileNamed("notes.txt");

        Assert.Equal(package, OpenRequest.PackagePath(new[] { "--autostart", other, "\"" + package + "\"" }));
        Assert.Null(OpenRequest.PackagePath(new[] { other, Path.Combine(_dir, "gone.mhdeck"), "--x.mhdeck" }));
        Assert.Null(OpenRequest.PackagePath(null));
    }

    [Theory]
    [InlineData("deck.mhdeck", OpenKind.Profile)]
    [InlineData("Obs.streamDeckPlugin", OpenKind.Plugin)]
    [InlineData("Icons.STREAMDECKICONPACK", OpenKind.IconPack)]
    public void StreamDeckFiles_AreOpenedToo(string name, OpenKind kind)
    {
        string file = FileNamed(name);

        Assert.Equal(file, OpenRequest.PackagePath(new[] { file }));
        Assert.Equal(kind, OpenRequest.KindOf(file));
        Assert.Null(OpenRequest.KindOf(file + ".exe"));
    }

    [Fact]
    public void ASecondStart_HandsTheFile_ToTheRunningInstance()
    {
        string name = "mh_test_" + Guid.NewGuid().ToString("N");
        string package = FileNamed("sent.mhdeck");
        var got = new System.Collections.Concurrent.BlockingCollection<string>();
        using var channel = OpenFileChannel.Listen(name, got.Add);

        Assert.True(OpenFileChannel.Send(name, FileNamed("notes.txt"), TimeSpan.FromSeconds(5)));   // taken, and ignored
        Assert.True(OpenFileChannel.Send(name, package, TimeSpan.FromSeconds(5)));

        Assert.True(got.TryTake(out var path, TimeSpan.FromSeconds(10)));
        Assert.Equal(package, path);
        Assert.Empty(got);
    }

    [Fact]
    public void NobodyListening_IsReported() =>
        Assert.False(OpenFileChannel.Send("mh_test_" + Guid.NewGuid().ToString("N"), "a.mhdeck", TimeSpan.FromMilliseconds(100)));
}
