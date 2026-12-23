using System.IO.Compression;
using MasterHub.Core.Integrations.StreamDeck;

namespace MasterHub.Core.Tests;

public sealed class PluginInstallTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mh_plug_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    [Fact]
    public async Task InstallPackage_ZipSlipEntriesAreNotExtractedOutsidePluginFolder()
    {
        string plugins = Path.Combine(_root, "plugins");
        string elgato = Path.Combine(_root, "elgato");
        Directory.CreateDirectory(plugins);
        Directory.CreateDirectory(elgato);

        string pkg = Path.Combine(_root, "evil.streamDeckPlugin");
        using (var zip = ZipFile.Open(pkg, ZipArchiveMode.Create))
        {
            AddEntry(zip, "com.test.evil.sdPlugin/manifest.json",
                "{\"UUID\":\"com.test.evil\",\"Name\":\"Evil\",\"Version\":\"1.0\",\"CodePath\":\"plugin.js\",\"Actions\":[]}");
            AddEntry(zip, "com.test.evil.sdPlugin/../../escaped.txt", "pwned");
            AddEntry(zip, "com.test.evil.sdPlugin/..\\..\\escaped2.txt", "pwned");
        }

        using var host = new StreamDeckPluginHost(28999, plugins, elgato);
        await host.InstallPluginPackageAsync(pkg);

        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(_root, "escaped2.txt")));
        Assert.False(File.Exists(Path.Combine(plugins, "escaped.txt")));
        Assert.True(File.Exists(Path.Combine(plugins, "com.test.evil.sdPlugin", "manifest.json")));
    }

    private (string Plugins, string Elgato) Folders()
    {
        string plugins = Path.Combine(_root, "plugins"), elgato = Path.Combine(_root, "elgato");
        Directory.CreateDirectory(plugins);
        Directory.CreateDirectory(elgato);
        return (plugins, elgato);
    }

    private string Package(string version, string extraFile)
    {
        string path = Path.Combine(_root, $"clock-{version}.streamDeckPlugin");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        AddEntry(zip, "com.test.clock.sdPlugin/manifest.json",
            $"{{\"UUID\":\"com.test.clock\",\"Name\":\"Clock\",\"Version\":\"{version}\",\"CodePath\":\"plugin.exe\",\"Actions\":[]}}");
        AddEntry(zip, "com.test.clock.sdPlugin/" + extraFile, version);
        return path;
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => File.Exists(p) ? Convert.ToHexString(File.ReadAllBytes(p)) + File.GetLastWriteTimeUtc(p).Ticks : "folder");

    [Fact]
    public async Task ThePluginsOfTheElgatoApp_AreUsed_ButNothingOfTheirsIsWrittenOrDeleted()
    {
        var (plugins, elgato) = Folders();
        string folder = Path.Combine(elgato, "com.test.theirs.sdPlugin");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "manifest.json"), "ELGATO\0\0 not readable by anyone else"u8.ToArray());
        File.WriteAllText(Path.Combine(folder, "en.json"), "{\"Name\":\"Theirs\",\"com.test.theirs.go\":{\"Name\":\"Go\"}}");
        File.WriteAllText(Path.Combine(folder, "plugin.exe"), "x");
        var before = Snapshot(elgato);

        using var host = new StreamDeckPluginHost(28999, plugins, elgato);
        host.RefreshPlugins();

        var plugin = Assert.Single(host.InstalledPlugins);
        Assert.True(plugin.IsReadOnly);
        Assert.False(await host.UninstallPluginAsync(plugin.PluginUuid));
        Assert.Equal(before, Snapshot(elgato));
        Assert.Single(host.InstalledPlugins);
    }

    [Fact]
    public async Task AnUpdateThatCannotReplaceTheFolder_KeepsTheInstalledVersionWhole()
    {
        var (plugins, elgato) = Folders();
        using var host = new StreamDeckPluginHost(28999, plugins, elgato);
        Assert.NotNull(await host.InstallPluginPackageAsync(Package("1.0", "old.txt")));
        string folder = Path.Combine(plugins, "com.test.clock.sdPlugin");
        string newer = Package("2.0", "new.txt");

        using (File.Open(Path.Combine(folder, "old.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var refused = await Assert.ThrowsAsync<PluginInUseException>(() => host.InstallPluginPackageAsync(newer));
            Assert.Equal("Clock", refused.PluginName);
        }
        Assert.Contains("1.0", File.ReadAllText(Path.Combine(folder, "manifest.json")));
        Assert.True(File.Exists(Path.Combine(folder, "old.txt")));
        Assert.False(File.Exists(Path.Combine(folder, "new.txt")));

        var updated = await host.InstallPluginPackageAsync(newer);
        Assert.Equal("2.0", updated?.Version);
        Assert.False(File.Exists(Path.Combine(folder, "old.txt")), "a file of the old version stayed");
        Assert.Equal(new[] { folder }, Directory.GetDirectories(plugins));   // no unpacking folder is left behind
    }

    /// <summary>The worst case: the old version is already set aside, the new one cannot take its place and the old one cannot go back.</summary>
    [Fact]
    public async Task AnUpdateThatIsCutOffHalfway_NeverLosesTheInstalledVersion()
    {
        var (plugins, elgato) = Folders();
        string folder = Path.Combine(plugins, "com.test.clock.sdPlugin");
        using (var host = new StreamDeckPluginHost(28999, plugins, elgato))
        {
            Assert.NotNull(await host.InstallPluginPackageAsync(Package("1.0", "old.txt")));
            host.MoveFolder = (from, to) =>
            {
                if (to == folder) throw new IOException("in use");
                Directory.Move(from, to);
            };
            await Assert.ThrowsAsync<PluginInUseException>(() => host.InstallPluginPackageAsync(Package("2.0", "new.txt")));
            Assert.False(Directory.Exists(folder));
        }

        using var next = new StreamDeckPluginHost(29190, plugins, elgato);
        await next.StartAsync();

        Assert.Equal("1.0", Assert.Single(next.InstalledPlugins).Version);
        Assert.Equal("1.0", File.ReadAllText(Path.Combine(folder, "old.txt")));
        Assert.Equal(new[] { folder }, Directory.GetDirectories(plugins));
    }

    [Fact]
    public async Task ManyKeysOfOnePlugin_StartItOnce()
    {
        var (plugins, elgato) = Folders();
        string folder = Path.Combine(plugins, "com.test.many.sdPlugin");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manifest.json"),
            "{\"UUID\":\"com.test.many\",\"Name\":\"Many\",\"Version\":\"1.0\",\"CodePath\":\"run.cmd\",\"Actions\":[]}");
        File.WriteAllText(Path.Combine(folder, "run.cmd"), "@echo started>>\"%~dp0starts.txt\"\r\n@ping -n 4 127.0.0.1 >nul\r\n");
        using var host = new StreamDeckPluginHost(29180, plugins, elgato);
        host.RefreshPlugins();

        using var together = new Barrier(8);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() =>
        {
            together.SignalAndWait();
            return host.StartPluginAsync("com.test.many");
        }, TaskCreationOptions.LongRunning).Unwrap()));

        string starts = Path.Combine(folder, "starts.txt");
        Assert.True(SpinWait.SpinUntil(() => File.Exists(starts), 5000), "the plugin did not start");
        await Task.Delay(500);
        Assert.Single(await File.ReadAllLinesAsync(starts));
        await host.StopPluginAsync("com.test.many");
    }

    private static void AddEntry(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }
}
