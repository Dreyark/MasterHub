using System;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Profiles.Packages;
using MasterHub.Core.SystemControl;

namespace MasterHub.Avalonia;

/// <summary>Opening a <c>.mhdeck</c> package from Explorer (T-34 #23): at start, or handed over by a second start.</summary>
public partial class App
{
    private OpenFileChannel? _openFiles;

    private void StartOpenFileRequests(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _openFiles = OpenFileChannel.Listen(OpenFileChannel.DefaultName, path => Dispatcher.UIThread.Post(() =>
        {
            Services?.GetService<ITrayService>()?.RestoreFromTray();
            OpenPackage(path);
        }));

        if (OpenRequest.PackagePath(desktop.Args) is { } first)
            Dispatcher.UIThread.Post(() => OpenPackage(first), DispatcherPriority.Background);
    }

    // The import is the one the Profiles page runs, with its question about programs the package would start.
    private static void OpenPackage(string path) =>
        Services?.GetService<MasterHub.Avalonia.ViewModels.MainViewModel>()?.OpenPackageFile(path);
}
