using MasterHub.Core.Rendering;

namespace MasterHub.Tests;

/// <summary>Icons of Store apps (T-34 #1): asked from the shell by AUMID, so no path inside the package is stored.</summary>
public sealed class StoreAppIconTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_store_icons_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Theory]
    [InlineData(@"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", true)]
    [InlineData(@"SHELL:appsfolder\Some.App_1!App", true)]
    [InlineData(@"shell:AppsFolder\", false)]
    [InlineData(@"C:\Windows\notepad.exe", false)]
    [InlineData("", false)]
    public void StoreTargets_AreRecognised(string target, bool expected) =>
        Assert.Equal(expected, AppIconExtractorService.IsStoreAppTarget(target));

    [Fact]
    public void AnAppThatIsNotInstalled_GivesNoIcon_AndNoFile()
    {
        var service = new AppIconExtractorService(_dir);

        Assert.Null(service.ExtractAndSaveIcon(@"shell:AppsFolder\No.Such.App_0000000000000!App"));
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
