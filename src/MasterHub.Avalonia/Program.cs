using Avalonia;
using System;
using MasterHub.Core.Devices;

namespace MasterHub.Avalonia;

class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // before anything asks for the data folder or looks for a module
        if (TestCopy.IsAskedFor(args)) TestCopy.TurnOn();

        if (args.Length >= 2 && args[0].Equals("--watchdog", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[1], out int parentPid))
        {
            HardwareWatchdog.RunWatchdogProcess(parentPid);
            return;
        }

        // Dwie instancje walczyłyby o wyłączny dostęp do USB HID oraz port 28123 hosta wtyczek Stream Deck
        // (typowo: autostart + ręczne uruchomienie). Druga instancja kończy się bez efektów ubocznych.
        using var singleInstanceMutex = new System.Threading.Mutex(true,
            TestCopy.IsOn ? @"Local\MasterHub.Avalonia.TestCopy" : @"Local\MasterHub.Avalonia.SingleInstance", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            // Opened with a package: the running instance imports it
            if (MasterHub.Core.Profiles.Packages.OpenRequest.PackagePath(args) is { } package)
                MasterHub.Core.SystemControl.OpenFileChannel.Send(MasterHub.Core.SystemControl.OpenFileChannel.DefaultName, package, TimeSpan.FromSeconds(5));
            return;
        }

        HardwareWatchdog.Initialize();

        // Wyjątki w wątkach tła (pętla USB, Task.Run) omijają blok catch poniżej - bez tego handlera
        // proces padał bez śladu w crash.log. Wygaszanie sprzętu realizuje HardwareWatchdog.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrashLog(e.ExceptionObject?.ToString() ?? "Unknown exception");
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) =>
            WriteCrashLog("[UnobservedTaskException] " + e.Exception);

        try
        {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            try
            {
                MasterHubManager.ExtinguishAllHardware();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

            WriteCrashLog(ex.ToString());
            Console.Error.WriteLine(ex);
            throw;
        }
    }

    private static void WriteCrashLog(string text)
    {
        try
        {
            var dir = AppFolder.Path;
            System.IO.Directory.CreateDirectory(dir);
            var path = System.IO.Path.Combine(dir, "crash.log");
            // Dopisujemy zamiast nadpisywać - pierwsza przyczyna awarii nie może zostać zgubiona.
            if (System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 512 * 1024)
            {
                System.IO.File.Delete(path);
            }
            System.IO.File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
