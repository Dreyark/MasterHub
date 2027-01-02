using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Models;
using Xunit;

namespace MasterHub.Core.Tests;

/// <summary>T-29: the module test, the hardware journal, the redacted report and the self-checks.</summary>
public class DiagnosticsTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class Hardware : IDiagnosticsHardware
    {
        public List<string> Sent { get; } = new();
        public int Released;
        public int FailAt = -1;
        public bool Connected = true;
        public IReadOnlyList<ModuleStatus> ModuleStatuses => [];
        public bool IsStandby => false;
        public bool HoldModule(MasterHubModuleType module) => Connected;
        public void ReleaseModule(MasterHubModuleType module) => Released++;
        public bool IsModuleHeld(MasterHubModuleType module) => false;
        public int ShowTestColour(MasterHubModuleType module, int index, byte r, byte g, byte b)
        {
            Sent.Add($"{index}:{r},{g},{b}");
            return Sent.Count == FailAt ? 7 : 0;
        }
        public int ShowTestPicture(int key, byte[] jpeg, bool? overlap = null) => 0;
        public bool OverlapPictures { get; set; }
        public TimeSpan MeasureModuleSearch() => TimeSpan.FromMilliseconds(3);
        public IReadOnlyList<ModuleRead> ReadModule(MasterHubModuleType module) => [];
        public DeckCounters Counters => default;
        public event Action<MasterHubModuleType, HardwareFaultKind, string>? HardwareFault { add { } remove { } }
    }

    private static Task NoDelay(TimeSpan time, CancellationToken ct) => Task.CompletedTask;

    [Fact]
    public void Holds_ExpireWhenNotRenewed()
    {
        long now = 1000;
        var holds = new ModuleHolds(() => now);
        holds.Hold(MasterHubModuleType.KeyDeck15);

        now += ModuleHolds.LeaseMs - 1;
        Assert.True(holds.IsHeld(MasterHubModuleType.KeyDeck15));
        Assert.False(holds.IsHeld(MasterHubModuleType.DialDisplay));

        holds.Hold(MasterHubModuleType.KeyDeck15);   // renewed
        now += ModuleHolds.LeaseMs - 1;
        Assert.True(holds.IsHeld(MasterHubModuleType.KeyDeck15));

        now += 1;
        Assert.False(holds.IsHeld(MasterHubModuleType.KeyDeck15));
    }

    [Fact]
    public void Plan_ShowsEverythingThenEachOne_AndNothingOnRollers()
    {
        var faders = ModuleTest.Plan(MasterHubModuleType.Fader5);

        Assert.Equal(5 + 5 * 2, faders.Count);
        Assert.Equal(new[] { TestColour.Red, TestColour.Green, TestColour.Blue, TestColour.White, TestColour.Off },
            faders.Take(5).Select(s => s.Colour));
        Assert.All(faders.Take(5), s => Assert.Equal(-1, s.Index));
        Assert.Equal(Enumerable.Range(0, 5), faders.Skip(5).Where(s => s.Colour == TestColour.White).Select(s => s.Index));
        Assert.Empty(ModuleTest.Plan(MasterHubModuleType.RollerDial));
        Assert.Equal(35, ModuleTest.Plan(MasterHubModuleType.KeyDeck15).Count);
    }

    [Fact]
    public async Task Run_SendsEveryStep_AndGivesTheModuleBack()
    {
        var hardware = new Hardware();

        bool done = await ModuleTest.RunAsync(hardware, MasterHubModuleType.DialDisplay, delay: NoDelay);

        Assert.True(done);
        Assert.Equal(5, hardware.Sent.Count);
        Assert.Equal("-1:255,0,0", hardware.Sent[0]);
        Assert.Equal(1, hardware.Released);
    }

    [Fact]
    public async Task Run_StopsAndReleases_WhenTheModuleGoesOrTheTestIsCancelled()
    {
        var failing = new Hardware { FailAt = 2 };
        Assert.False(await ModuleTest.RunAsync(failing, MasterHubModuleType.Knob3, delay: NoDelay));
        Assert.Equal(2, failing.Sent.Count);
        Assert.Equal(1, failing.Released);

        var cancelled = new Hardware();
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => ModuleTest.RunAsync(cancelled, MasterHubModuleType.Knob3,
            (_, number, _) => { if (number == 3) cts.Cancel(); }, cts.Token, NoDelay));
        Assert.Equal(3, cancelled.Sent.Count);
        Assert.Equal(1, cancelled.Released);
    }

    [Fact]
    public void Journal_CollapsesRepeats_MergesTheDoubleAttach_AndForgetsAfterAnHour()
    {
        var clock = new Clock();
        var journal = new DiagnosticsJournal(clock);

        journal.Add(MasterHubModuleType.KeyDeck15, JournalKind.Attached);
        clock.Now += TimeSpan.FromSeconds(1);
        journal.Add(MasterHubModuleType.KeyDeck15, JournalKind.Attached);   // the double report at start
        journal.Add(MasterHubModuleType.KeyDeck15, JournalKind.PictureFailed, "code 2");
        journal.Add(MasterHubModuleType.KeyDeck15, JournalKind.PictureFailed, "code 2");

        var notes = journal.Notes();
        Assert.Equal(2, notes.Count);
        Assert.Equal(1, notes[0].Count);
        Assert.Equal(2, notes[1].Count);

        clock.Now += TimeSpan.FromMinutes(61);
        Assert.Empty(journal.Notes());
        Assert.Equal(2, journal.Counters().Single(c => c.Kind == JournalKind.PictureFailed).Count);
    }

    [Fact]
    public void Journal_KeepsTheNewestNotes_ButCountsEverything()
    {
        var journal = new DiagnosticsJournal(new Clock());

        for (int i = 0; i < DiagnosticsJournal.MaxNotes + 50; i++)
            journal.Add(MasterHubModuleType.Fader5, JournalKind.LightsFailed, "code " + i);

        Assert.Equal(DiagnosticsJournal.MaxNotes, journal.Notes().Count);
        Assert.Equal("code 50", journal.Notes()[0].Detail);
        Assert.Equal(DiagnosticsJournal.MaxNotes + 50, journal.Counters().Single().Count);
    }

    [Fact]
    public void Report_HasNoSerialsPathsSecretsOrOwnHosts()
    {
        var redactor = new ReportRedactor(["ABC123456789"], "johnny", "DESKTOP-JOHNNY", @"C:\Users\johnny");
        var input = new ReportInput
        {
            AppVersion = "0.2.0",
            Modules = [new ModuleStatus(MasterHubModuleType.KeyDeck15, true, "ABC123456789")],
            Checks = [new DoctorCheck(CheckStatus.Ok, "Node.js for plugins", @"20.1 C:\Users\other person\node.exe")],
            Log =
            [
                (DateTime.Today, "Connecting (SN: ZZZ999888777) HID: \\\\?\\hid#vid_2516&pid_01fe#7&2a&0&0000#{4d1e55b2}"),
                (DateTime.Today, "Autostart: C:\\Users\\johnny\\apps\\MasterHub.exe for johnny on DESKTOP-JOHNNY"),
                (DateTime.Today, "Authorization: Bearer abcdefghijklmnop token=hunter2secret"),
                (DateTime.Today, "[Network] 3 outbound call(s) in the last 60 s: api.spotify.com ×2, home.johnsmith.duckdns.org ×1")
            ]
        };

        string report = DiagnosticsReport.Build(input, redactor);

        Assert.DoesNotContain("ABC123456789", report);
        Assert.Contains("…6789", report);
        Assert.DoesNotContain("ZZZ999888777", report);
        Assert.DoesNotContain("vid_2516", report);
        Assert.DoesNotContain("johnny", report, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("other person", report);
        Assert.DoesNotContain("hunter2secret", report);
        Assert.DoesNotContain("abcdefghijklmnop", report);
        Assert.DoesNotContain("duckdns", report);
        Assert.Contains("api.spotify.com ×2", report);
        Assert.Contains("<own host> ×1", report);
    }

    private sealed class Probe : ISystemProbe
    {
        public bool Broken;
        public int VisibleModules() => Broken ? throw new InvalidOperationException("no bus") : 2;
        public bool IsPortListening(int port) => port == SystemChecks.PluginPort;
        public NodeResolution FindNode() => new(null, null, NodeProblem.Missing, 20);
        public string? FindBrowser() => @"C:\Edge\msedge.exe";
        public bool HasRtss() => false;
        public bool DpapiRoundTrip() => !Broken;
        public bool AutostartEnabled() => false;
        public bool OfficialAppRunning() => false;
    }

    [Fact]
    public void SystemChecks_ReportEachThing_AndSurviveAFailingProbe()
    {
        var good = SystemChecks.Run(new Probe()).ToDictionary(c => c.Key!);

        Assert.Equal(CheckStatus.Ok, good["Usb"].Status);
        Assert.Equal("2", good["Usb"].Detail);
        Assert.Equal(CheckStatus.Ok, good["PluginPort"].Status);
        Assert.Equal(CheckStatus.Warning, good["Node"].Status);
        Assert.Equal(CheckStatus.Warning, good["Rtss"].Status);
        Assert.Equal((CheckStatus.Ok, "off"), (good["Autostart"].Status, good["Autostart"].Detail));

        var broken = SystemChecks.Run(new Probe { Broken = true }).ToDictionary(c => c.Key!);
        Assert.Equal((CheckStatus.Failed, "InvalidOperationException"), (broken["Usb"].Status, broken["Usb"].Detail));
        Assert.Equal(CheckStatus.Failed, broken["Dpapi"].Status);
        Assert.Equal(good.Count, broken.Count);
    }

    [Fact]
    public void EveryCheckKindAndColour_HasAText_InEveryLanguage()
    {
        var keys = SystemChecks.Run(new Probe()).SelectMany(c => c.Key == "Autostart"
                ? new[] { "Diag_Check_" + c.Key }
                : new[] { "Diag_Check_" + c.Key, "Diag_Hint_" + c.Key })
            .Concat(Enum.GetNames<JournalKind>().Select(k => "Diag_Kind_" + k))
            .Concat(Enum.GetNames<TestColour>().Select(k => "Diag_Colour_" + k))
            .ToList();

        var folder = System.IO.Path.Combine(FindRepositoryRoot(), "src", "MasterHub.Core", "Localization", "Locales");
        foreach (string file in System.IO.Directory.GetFiles(folder, "*.json"))
        {
            using var json = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(file));
            Assert.All(keys, key => Assert.True(json.RootElement.TryGetProperty(key, out _), $"{key} in {System.IO.Path.GetFileName(file)}"));
        }
    }

    private static string FindRepositoryRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "MasterHub.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public void PerfLine_OnlyWhenSomethingWasSent()
    {
        var before = new DeckCounters(10, 1, 100, 0, 5, 0);

        Assert.Null(DeckPerfLine.Format(before, before with { KeyPicturesSkipped = 40 }, TimeSpan.FromMinutes(1)));
        Assert.Equal("[Deck] last 60 s: keys 4 sent (25 ms each), 2 unchanged, LEDs 3 sent, 0 unchanged",
            DeckPerfLine.Format(before, before with { KeyPictures = 14, KeyPicturesSkipped = 3, KeyMilliseconds = 200, LedSent = 8 }, TimeSpan.FromMinutes(1)));
    }
}
