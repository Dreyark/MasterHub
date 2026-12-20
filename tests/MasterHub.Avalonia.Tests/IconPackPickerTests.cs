using System.IO.Compression;
using System.Text;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels.Inspector;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.UiTests;

/// <summary>The icon picker with an imported pack (T-21b).</summary>
public sealed class IconPackPickerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_packui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string Pack()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "test.streamDeckIconPack");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string text)
        {
            using var stream = zip.CreateEntry(name).Open();
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        Add("manifest.json", """{ "Name": "Shapes", "Author": "Someone" }""");
        Add("icons.json", """[ { "path": "circle.svg", "name": "Circle", "tags": ["round"] }, { "path": "square.svg", "name": "Square", "tags": [] } ]""");
        Add("icons/circle.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><circle cx='5' cy='5' r='4' fill='#4ADE80'/></svg>");
        Add("icons/square.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><rect width='8' height='8' x='1' y='1' fill='#38BDF8'/></svg>");
        return path;
    }

    [AvaloniaFact]
    public async Task AnImportedPack_IsChosen_Searched_PickedFrom_AndRemoved()
    {
        var vm = new IconPickerViewModel(packs: new IconPackStore(_dir));
        string? picked = null;
        vm.PickedPicture += path => picked = path;

        await vm.ImportPackAsync(Pack());

        Assert.False(vm.IsLibrarySource);
        Assert.Equal(2, vm.Results.Count);
        Assert.All(vm.Results, r => Assert.NotNull(r.Preview));
        Shot.Render(new IconLibraryPickerView { DataContext = vm }, "inspector_iconpack", 340, 300);

        vm.Query = "round";
        vm.PickCommand.Execute(Assert.Single(vm.Results).Name);
        Assert.True(File.Exists(picked));

        vm.RemovePackCommand.Execute(null);
        Assert.True(vm.IsLibrarySource);
        Assert.Single(vm.Sources);
    }
}
