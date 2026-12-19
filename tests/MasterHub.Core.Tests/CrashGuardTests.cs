using MasterHub.Core.Devices;
using MasterHub.Core.Notices;

namespace MasterHub.Core.Tests;

/// <summary>T-35 #6: the crash guard restarts MasterHub in the tray after a real crash (capped), and leaves a scrubbed report.</summary>
public sealed class CrashGuardTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_crash_" + Guid.NewGuid().ToString("N"));
    private static readonly DateTime Now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
    private static readonly int Crash = unchecked((int)0xE0434352);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ── what is a crash ─────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, false)]                                    // a normal exit
    [InlineData(1, false)]                                    // Task Manager "End task" / taskkill /f
    [InlineData(-1, false)]
    [InlineData(unchecked((int)0x40010004), false)]
    [InlineData(unchecked((int)0xC000013A), false)]           // log-off / Ctrl+C
    [InlineData(unchecked((int)0xE0434352), true)]            // an unhandled .NET exception
    [InlineData(unchecked((int)0xC0000005), true)]            // access violation
    [InlineData(unchecked((int)0xC00000FD), true)]            // stack overflow
    public void OnlyARealCrash_IsACrashExit(int code, bool crash) => Assert.Equal(crash, CrashGuardPolicy.IsCrashExit(code));

    [Fact]
    public void ACrash_IsRestarted_ButNotACleanExit_ATaskManagerKill_OrAShutdown()
    {
        var none = Array.Empty<DateTime>();
        Assert.Equal(RestartVerdict.Restart, CrashGuardPolicy.Decide(false, Crash, false, none, Now));
        Assert.Equal(RestartVerdict.CleanExit, CrashGuardPolicy.Decide(true, Crash, false, none, Now));
        Assert.Equal(RestartVerdict.NotACrash, CrashGuardPolicy.Decide(false, 1, false, none, Now));         // the user ended it
        Assert.Equal(RestartVerdict.NotACrash, CrashGuardPolicy.Decide(false, null, false, none, Now));      // exit code unknown: never guess
        Assert.Equal(RestartVerdict.WindowsShuttingDown, CrashGuardPolicy.Decide(false, Crash, true, none, Now));
    }

    [Fact]
    public void AtMostThreeRestartsInTenMinutes_ThenTheLoopIsLeftAlone()
    {
        var two = new[] { Now.AddMinutes(-9), Now.AddMinutes(-5) };
        Assert.Equal(RestartVerdict.Restart, CrashGuardPolicy.Decide(false, Crash, false, two, Now));

        var three = new[] { Now.AddMinutes(-9), Now.AddMinutes(-5), Now.AddMinutes(-1) };
        Assert.Equal(RestartVerdict.TooManyRestarts, CrashGuardPolicy.Decide(false, Crash, false, three, Now));

        var old = new[] { Now.AddMinutes(-40), Now.AddMinutes(-30), Now.AddMinutes(-11) };   // all outside the window
        Assert.Equal(RestartVerdict.Restart, CrashGuardPolicy.Decide(false, Crash, false, old, Now));
    }

    [Fact]
    public void TheRestartHistory_SurvivesTheGuardProcess_AndForgetsOldRestarts()
    {
        string path = Path.Combine(_dir, "restarts.json");
        var history = new RestartHistory(path);
        history.Add(Now.AddMinutes(-30));
        history.Add(Now.AddMinutes(-2));

        var other = new RestartHistory(path);                                    // another guard process
        Assert.Equal(new[] { Now.AddMinutes(-2) }, other.Recent(Now));

        File.WriteAllText(path, "{ damaged");
        Assert.Empty(new RestartHistory(path).Recent(Now));
    }

    // ── scrubbing ───────────────────────────────────────────────────────────────────────────

    private static string Scrub(string text) => CrashScrubber.Scrub(text, "Jan", "DESKTOP-7K2", @"C:\Users\Jan");

    [Fact]
    public void Scrubber_TakesOutNamesPathsAddressesAndSecrets()
    {
        string text = @"at Load() in C:\Users\Jan\AppData\Roaming\MasterHub\settings.json; user Jan on DESKTOP-7K2; mail jan.kowalski@example.com; " +
                      "Authorization: Bearer abc123def456; deck at 192.168.1.100; blob enc:v1:AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAArfqXfQvfR0uKtnjpOi";

        string clean = Scrub(text);

        Assert.DoesNotContain("Jan", clean.Replace("<user>", ""));
        Assert.DoesNotContain("DESKTOP", clean);
        Assert.DoesNotContain("example.com", clean);
        Assert.DoesNotContain("abc123def456", clean);
        Assert.DoesNotContain("192.168", clean);
        Assert.DoesNotContain("AQAAANCMnd8", clean);
        Assert.Contains("%USERPROFILE%", clean);
        Assert.Contains("settings.json", clean);                                  // what is useful stays
    }

    [Fact]
    public void Scrubber_KeepsWhatAStackTraceNeeds()
    {
        string text = "Microsoft.Win32.Registry, Version=10.0.0.0, Culture=neutral\nconnect 127.0.0.1:28123";
        Assert.Equal(text, Scrub(text));
        Assert.Equal("al and ed", CrashScrubber.Scrub("al and ed", "al", "ed", @"C:\Users\al"));   // two-letter names would shred ordinary words
    }

    // ── the report ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheReport_HasTheFirstLine_AScrubbedCutDetail_AndTheLastSixtyLogLines()
    {
        var log = Enumerable.Range(0, 100).Select(i => (Now.AddSeconds(i), $"line {i} by Jan")).ToList();
        string exception = "System.InvalidOperationException: bad state for Jan\n   at X.Y() in C:\\Users\\Jan\\src\\x.cs:line 3\n" + new string('x', 20000);

        var report = CrashReporter.Build(exception, log, Now, "Jan", "DESKTOP-7K2", @"C:\Users\Jan");

        Assert.Equal("System.InvalidOperationException: bad state for <user>", report.Reason);
        Assert.True(report.Details.Length <= CrashReporter.MaxDetails);
        Assert.DoesNotContain("Jan", report.Details.Replace("<user>", ""));
        Assert.Equal(CrashReporter.LogLines, report.Log.Count);
        Assert.EndsWith("line 99 by <user>", report.Log[^1]);
        Assert.DoesNotContain(report.Log, l => l.Contains("line 39 "));          // only the last 60
    }

    [Fact]
    public void TheGuard_CompletesTheReportOfThisCrash_OrWritesAShortOneWhenNoExceptionWasSeen()
    {
        var store = new CrashReportStore(Path.Combine(_dir, "last-crash.json"));

        CrashReporter.Complete(store, unchecked((int)0xC0000005), restarted: true, Now);          // a native crash left nothing
        var native = store.Load()!;
        Assert.True(native.Restarted);
        Assert.Contains("C0000005", native.Reason);

        store.Save(new CrashReport { TimeUtc = Now.AddSeconds(-5), Reason = "System.Exception: boom" });
        CrashReporter.Complete(store, Crash, restarted: false, Now);                              // the exception report of this crash
        var managed = store.Load()!;
        Assert.Equal("System.Exception: boom", managed.Reason);
        Assert.False(managed.Restarted);
        Assert.Equal(Crash, managed.ExitCode);

        managed.Seen = true;
        store.Save(managed);
        CrashReporter.Complete(store, Crash, restarted: true, Now.AddSeconds(10));                // the old one was already read: a new report
        Assert.False(store.Load()!.Seen);
    }

    [Fact]
    public void TheBanner_IsShownOnce_WithTheRightWords()
    {
        var store = new CrashReportStore(Path.Combine(_dir, "last-crash.json"));
        var notices = new NoticeCenter(() => Now);
        string Text(string key, string fallback) => fallback;

        Assert.False(CrashReportNotice.ShowIfUnseen(store, notices, Text));                      // no crash: no banner

        store.Save(new CrashReport { TimeUtc = Now, Restarted = true, Reason = "x" });
        Assert.True(CrashReportNotice.ShowIfUnseen(store, notices, Text));
        var notice = Assert.Single(notices.Current);
        Assert.Equal(NoticeLevel.Error, notice.Level);
        Assert.Contains("started again", notice.Text);
        Assert.Contains("last-crash.json", notice.Text);

        Assert.False(CrashReportNotice.ShowIfUnseen(store, notices, Text));                      // the next start: already told
        Assert.True(store.Load()!.Seen);

        store.Save(new CrashReport { TimeUtc = Now.AddHours(1), Restarted = false });
        CrashReportNotice.ShowIfUnseen(store, notices, Text);
        Assert.DoesNotContain("started again", notices.Current[^1].Text);
    }

    // ── the Settings switch ─────────────────────────────────────────────────────────────────

    [Fact]
    public void WhenRestartIsSwitchedOff_ACrashIsNotRestarted_ButOtherEndsKeepTheirOwnVerdict()
    {
        var none = Array.Empty<DateTime>();
        Assert.Equal(RestartVerdict.Disabled, CrashGuardPolicy.Decide(false, Crash, false, none, Now, restartEnabled: false));
        Assert.Equal(RestartVerdict.CleanExit, CrashGuardPolicy.Decide(true, Crash, false, none, Now, restartEnabled: false));
        Assert.Equal(RestartVerdict.NotACrash, CrashGuardPolicy.Decide(false, 1, false, none, Now, restartEnabled: false));
        Assert.Equal(RestartVerdict.Restart, CrashGuardPolicy.Decide(false, Crash, false, none, Now, restartEnabled: true));
    }

    [Fact]
    public void TheSwitch_IsReadFromSettingsJson_AndAnythingUnclearMeansOn()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "settings.json");

        Assert.True(CrashGuardSettings.IsRestartEnabled(path));                                   // no file
        File.WriteAllText(path, """{"AppSettings":{"StartWithWindows":true}}""");
        Assert.True(CrashGuardSettings.IsRestartEnabled(path));                                   // an older file without the field
        File.WriteAllText(path, """{"AppSettings":{"RestartAfterCrash":false}}""");
        Assert.False(CrashGuardSettings.IsRestartEnabled(path));
        File.WriteAllText(path, """{"appsettings":{"restartaftercrash":true}}""");
        Assert.True(CrashGuardSettings.IsRestartEnabled(path));                                   // case does not matter
        File.WriteAllText(path, """{"RestartAfterCrash":false,"AppSettings":{}}""");
        Assert.True(CrashGuardSettings.IsRestartEnabled(path));                                   // only the AppSettings section counts
        File.WriteAllText(path, "{ damaged");
        Assert.True(CrashGuardSettings.IsRestartEnabled(path));
    }

    [Fact]
    public void WhatTheProfileServiceSaves_IsWhatTheGuardReads()
    {
        var service = new MasterHub.Core.Profiles.ProfileService(_dir, new MasterHub.Core.Security.SecretProtectionService());
        string path = Path.Combine(_dir, "settings.json");

        var settings = service.GetAppSettings();
        Assert.True(settings.RestartAfterCrash);                                                  // on by default
        settings.RestartAfterCrash = false;
        service.SaveAppSettings(settings);

        Assert.False(CrashGuardSettings.IsRestartEnabled(path));
        settings.RestartAfterCrash = true;
        service.SaveAppSettings(settings);
        Assert.True(CrashGuardSettings.IsRestartEnabled(path));
    }
}
