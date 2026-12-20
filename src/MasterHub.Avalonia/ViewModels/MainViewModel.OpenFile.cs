using System.IO;
using System.Threading.Tasks;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Notices;
using MasterHub.Core.Profiles.Packages;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>A file opened from outside the window, shown on the page where the same thing is done by hand.</summary>
public partial class MainViewModel
{
    public void OpenPackageFile(string path) => _ = OpenFileAsync(path);

    public async Task OpenFileAsync(string path, IconPackStore? packs = null)
    {
        switch (OpenRequest.KindOf(path))
        {
            case OpenKind.Profile:
                // the import of the Profiles page, with its question about programs the package would start
                Navigation.SelectPage(NavigationPage.Profiles);
                await Profiles.ImportProfileAsync(path);
                break;

            case OpenKind.Plugin:
                Navigation.SelectPage(NavigationPage.ActionStore);
                await ActionStore.OpenPluginFileAsync(path);
                break;

            case OpenKind.IconPack:
                // only pictures: added at once, and a banner says what came in
                var (message, pack) = await MasterHub.Avalonia.ViewModels.Inspector.IconPickerViewModel.ImportAsync(packs ?? new IconPackStore(), path);
                NoticeCenter.Shared.Post(pack != null ? NoticeLevel.Info : NoticeLevel.Warning, message, "open-pack:" + Path.GetFileName(path));
                break;
        }
    }
}
