using MasterHub.Avalonia.Services;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>A package opened from outside the window: shown on the Profiles page, where the import reports what happened.</summary>
public partial class MainViewModel
{
    public void OpenPackageFile(string path)
    {
        Navigation.SelectPage(NavigationPage.Profiles);
        _ = Profiles.ImportProfileAsync(path);
    }
}
