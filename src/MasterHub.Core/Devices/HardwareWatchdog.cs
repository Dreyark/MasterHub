using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using MasterHub.Core.Native;

namespace MasterHub.Core.Devices;

/// <summary>
/// Strażnik sprzętu MasterHub (Hardware Watchdog).
/// Zapewnia wygaszenie ekranów i diod LED w przypadku awarii (crash) lub nagłego zakończenia
/// procesu przez Menadżer zadań / zabicie procesu (SIGKILL / TerminateProcess).
/// </summary>
public static class HardwareWatchdog
{
    private const string CleanExitPrefix = "MasterHub_CleanExit_";
    private static EventWaitHandle? s_cleanExitEvent;
    private static string? s_flagFilePath;
    private static Process? s_watchdogProcess;
    private static int s_initialized;

    private static string GetEventName(int pid) => $"{CleanExitPrefix}{pid}";
    private static string GetFlagFilePath(int pid) => Path.Combine(Path.GetTempPath(), $"masterhub_clean_{pid}.flag");

    /// <summary>
    /// Inicjalizuje mechanizm strażnika: rejestruje uchwyty błędów procesu głównego
    /// oraz uruchamia ukryty proces monitorujący w tle.
    /// </summary>
    public static void Initialize()
    {
        if (TestCopy.IsOn) return;   // the guard process turns the real deck dark and restarts the app
        if (Interlocked.Exchange(ref s_initialized, 1) != 0) return;

        try
        {
            int currentPid = Environment.ProcessId;
            s_flagFilePath = GetFlagFilePath(currentPid);
            try { if (File.Exists(s_flagFilePath)) File.Delete(s_flagFilePath); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

            s_cleanExitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, GetEventName(currentPid));

            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            s_watchdogProcess = StartWatchdogProcess(currentPid);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HardwareWatchdog] Start failed: {ex.Message}");
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            MasterHubManager.ExtinguishAllHardware();
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        // T-35 #6: leave a scrubbed report for the next start (the guard process adds whether it restarted)
        CrashReporter.Write(e.ExceptionObject?.ToString() ?? "Unknown exception");
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        // W .NET Core nieobserwowany wyjątek Taska NIE kończy procesu. Wcześniej każdy taki wyjątek
        // (np. z "fire-and-forget" Task.Run, wyzwalany losowo przez GC) gasił ekrany i LED-y całego decka
        // mimo działającej aplikacji. Teraz tylko oznaczamy go jako obsłużony.
        e.SetObserved();
    }

    /// <summary>
    /// Sygnalizuje czyste i zamierzone wyjście z aplikacji (np. kliknięcie [X] lub Zakończ w zasobniku).
    /// Dzięki temu proces strażnika po wyjściu aplikacji nie podejmuje zbędnych działań.
    /// </summary>
    public static void SignalCleanExit()
    {
        try
        {
            s_cleanExitEvent?.Set();
            if (!string.IsNullOrEmpty(s_flagFilePath))
            {
                File.WriteAllText(s_flagFilePath, "clean");
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    /// <summary>
    /// Uruchamia ukryty proces potomny z flagą --watchdog <pid>.
    /// </summary>
    private static Process? StartWatchdogProcess(int currentPid)
    {
        try
        {
            var psi = BuildSelfStart($"--watchdog {currentPid}");
            return psi == null ? null : Process.Start(psi);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The command that starts this program again with <paramref name="args"/> (also through <c>dotnet MasterHub.Avalonia.dll</c> in a developer run).</summary>
    private static ProcessStartInfo? BuildSelfStart(string args)
    {
        string? procPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(procPath)) return null;

        var psi = new ProcessStartInfo
        {
            FileName = procPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        if (procPath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
            procPath.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string dllPath = typeof(HardwareWatchdog).Assembly.Location;
            string avaloniaDll = Path.Combine(Path.GetDirectoryName(dllPath) ?? "", "MasterHub.Avalonia.dll");
            psi.Arguments = File.Exists(avaloniaDll) ? $"\"{avaloniaDll}\" {args}" : $"\"{dllPath}\" {args}";
        }
        else
        {
            psi.Arguments = args;
        }
        return psi;
    }

    /// <summary>Argument of an instance the crash guard started: it opens in the tray, whatever the "start minimised" setting says.</summary>
    public const string RestartedArg = "--restarted";

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private static bool IsWindowsShuttingDown() => GetSystemMetrics(0x2000 /* SM_SHUTTINGDOWN */) != 0;

    /// <summary>
    /// After an unclean end: decides by <see cref="CrashGuardPolicy"/> whether to start MasterHub again (in the tray, after the deck had
    /// a moment to settle), and leaves the crash report. Everything is best effort - the guard must never fail loudly.
    /// </summary>
    private static void HandleUncleanEnd(int? exitCode)
    {
        try
        {
            var now = DateTime.UtcNow;
            var history = new RestartHistory();
            var verdict = CrashGuardPolicy.Decide(false, exitCode, IsWindowsShuttingDown(), history.Recent(now), now, CrashGuardSettings.IsRestartEnabled());

            if (exitCode is int code && CrashGuardPolicy.IsCrashExit(code))
                CrashReporter.Complete(new CrashReportStore(), code, verdict == RestartVerdict.Restart, now);

            if (verdict != RestartVerdict.Restart) return;

            Thread.Sleep(CrashGuardPolicy.SettleBeforeRestart);
            history.Add(DateTime.UtcNow);
            var psi = BuildSelfStart(RestartedArg);
            if (psi != null) Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[HardwareWatchdog] restart after a crash failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Główna pętla procesu strażnika (Watchdog).
    /// Oczekuje na zakończenie procesu nadrzędnego. W razie wykrycia zabicia procesu
    /// lub awarii natychmiast wygasza wszystkie podłączone moduły sprzętowe.
    /// </summary>
    public static void RunWatchdogProcess(int parentPid)
    {
        string eventName = GetEventName(parentPid);
        string flagFile = GetFlagFilePath(parentPid);

        EventWaitHandle? cleanExitEvent = null;
        try
        {
            cleanExitEvent = EventWaitHandle.OpenExisting(eventName);
        }
        catch
        {
            try { cleanExitEvent = new EventWaitHandle(false, EventResetMode.ManualReset, eventName); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        Process? parentProc = null;
        try
        {
            parentProc = Process.GetProcessById(parentPid);
        }
        catch
        {
            // Proces rodzica już nie żyje
        }

        int? exitCode = null;
        if (parentProc != null)
        {
            try
            {
                parentProc.WaitForExit();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        if (parentProc != null)
        {
            try { exitCode = parentProc.ExitCode; }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { /* unknown: no restart */ }
        }

        // Poczekaj na ewentualny sygnał czystego zamknięcia
        bool wasCleanExit = false;
        try
        {
            if (cleanExitEvent != null && cleanExitEvent.WaitOne(250))
            {
                wasCleanExit = true;
            }
            else if (File.Exists(flagFile))
            {
                wasCleanExit = true;
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        // Jeśli proces nie został zamknięty czysto (crash lub zabicie w Menadżerze zadań)
        if (!wasCleanExit)
        {
            // Daj systemowi Windows 100ms na zwolnienie uchwytów USB
            Thread.Sleep(100);

            // Wygaś moduły MasterHub (ponawiaj próbę do 5 razy w razie zwłoki sterownika USB)
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (MasterHubUsbTransport.ExtinguishAllConnectedDevices())
                    {
                        break;
                    }
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                Thread.Sleep(150);
            }

            HandleUncleanEnd(exitCode);
        }

        try { if (File.Exists(flagFile)) File.Delete(flagFile); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { cleanExitEvent?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        try { parentProc?.Dispose(); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }
}
