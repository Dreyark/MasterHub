using System.IO.Compression;
using System.Text;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Dialogs;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Notices;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.UiTests;

/// <summary>Stream Deck files opened from Explorer: a plugin is asked about, an icon pack is added and reported.</summary>
public sealed class OpenFileUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_openui_" + Guid.NewGuid().ToString("N"));

    public OpenFileUiTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [AvaloniaFact]
    public async Task APluginFromOutside_IsInstalledOnlyAfterYes()
    {
        var (host, fake) = FakePluginHost.Create();
        var confirm = new ConfirmDialogService();
        var page = new ActionStorePageViewModel(streamDeckHost: host, confirmDialog: confirm);
        string file = Path.Combine(_dir, "Thing.streamDeckPlugin");

        var refused = page.OpenPluginFileAsync(file);
        Assert.Contains("Thing.streamDeckPlugin", confirm.Current!.Message);
        confirm.Cancel();
        await refused;
        Assert.DoesNotContain("InstallPluginPackageAsync", fake.Calls);

        var accepted = page.OpenPluginFileAsync(file);
        confirm.Accept();
        await accepted;
        Assert.Contains("InstallPluginPackageAsync", fake.Calls);
    }

    [AvaloniaFact]
    public async Task AnUpdateOfAPluginInUse_IsNotCalledAWrongFile()
    {
        var (host, log) = LiveProxy<IStreamDeckPluginHost>.Create();
        log.Values["InstallPluginPackageAsync"] = Task.FromException<StreamDeckInstalledPlugin?>(new PluginInUseException("Clock"));
        var page = new ActionStorePageViewModel(streamDeckHost: host);   // no dialog service: every question is answered with yes

        await page.OpenPluginFileAsync(Path.Combine(_dir, "Clock.streamDeckPlugin"));

        Assert.Contains("Clock", page.StatusMessage);
        Assert.Equal(PluginTexts.InUse(new PluginInUseException("Clock")), page.StatusMessage);
    }

    [AvaloniaFact]
    public async Task AnIconPackFromOutside_IsAdded_AndSaidSo()
    {
        string file = Path.Combine(_dir, "Shapes.streamDeckIconPack");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            void Add(string name, string text)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
            Add("manifest.json", """{ "Name": "Outside shapes", "Author": "Someone" }""");
            Add("icons.json", """[ { "path": "circle.svg", "name": "Circle", "tags": [] } ]""");
            Add("icons/circle.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><circle cx='5' cy='5' r='4'/></svg>");
        }
        var main = StudioShotTests.BuildMain(Path.Combine(_dir, "data"), NavigationPage.Studio);
        var store = new IconPackStore(Path.Combine(_dir, "packs"));

        await main.OpenFileAsync(file, store);

        Assert.Equal("Outside shapes", Assert.Single(store.All()).Name);
        Assert.Contains(NoticeCenter.Shared.Current, n => n.Level == NoticeLevel.Info && n.Text.Contains("Outside shapes"));
    }
}
