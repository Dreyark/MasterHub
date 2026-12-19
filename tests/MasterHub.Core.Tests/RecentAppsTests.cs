using MasterHub.Core.Apps;

namespace MasterHub.Core.Tests;

/// <summary>T-01: the programs that were in front lately, for the "Link app…" picker.</summary>
public sealed class RecentAppsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_recent_" + Guid.NewGuid().ToString("N"));
    private DateTime _now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);
    private readonly List<string> _lookups = new();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string File_ => Path.Combine(_dir, "apps.json");

    private RecentAppsService Create() => new(File_, () => _now, name => { _lookups.Add(name); return $@"C:\Apps\{name}.exe"; });

    private void Advance(TimeSpan by) => _now += by;

    [Fact]
    public void TheMostRecentComesFirst_WithPathAndTitle()
    {
        var recent = Create();
        recent.Record("obs64", "OBS 30.0");
        Advance(TimeSpan.FromMinutes(1));
        recent.Record("chrome.exe", "YouTube - Chrome");

        Assert.Equal(new[] { "chrome", "obs64" }, recent.Recent.Select(r => r.ProcessName));   // ".exe" is dropped: a rule matches the bare name
        Assert.Equal(@"C:\Apps\obs64.exe", recent.Recent[1].ExePath);
        Assert.Equal("YouTube - Chrome", recent.Recent[0].LastTitle);
    }

    [Fact]
    public void ASightingWithoutATitle_KeepsTheLastTitle_AndTheSamePathIsLookedUpOnlyOnce()
    {
        var recent = Create();
        recent.Record("obs64", "OBS Scene Collection");
        Advance(TimeSpan.FromMinutes(5));
        recent.Record("OBS64", "");                                   // the same program, another casing, name only

        var only = Assert.Single(recent.Recent);
        Assert.Equal("OBS Scene Collection", only.LastTitle);
        Assert.Equal(_now, only.LastSeenUtc);
        Assert.Single(_lookups);                                      // the (costly) process lookup ran for the first sighting only
    }

    [Fact]
    public void TheListIsCapped_AndLongTitlesAreCut()
    {
        var recent = Create();
        for (int i = 0; i < RecentAppsService.Max + 10; i++)
        {
            Advance(TimeSpan.FromSeconds(1));
            recent.Record("app" + i, new string('x', 500));
        }

        Assert.Equal(RecentAppsService.Max, recent.Recent.Count);
        Assert.DoesNotContain(recent.Recent, r => r.ProcessName == "app0");          // the oldest ones were dropped
        Assert.All(recent.Recent, r => Assert.True(r.LastTitle.Length <= RecentAppsService.MaxTitle));
    }

    [Fact]
    public void TheFileIsWrittenAtMostEveryTwoMinutes_AndOnFlush_AndReadBack()
    {
        var recent = Create();
        recent.Record("first", "t");                                  // the first record writes at once
        Assert.True(File.Exists(File_));

        string before = File.ReadAllText(File_);
        Advance(TimeSpan.FromSeconds(30));
        recent.Record("second", "t");
        Assert.Equal(before, File.ReadAllText(File_));                // within 2 minutes: not written again

        recent.Flush();                                               // e.g. at shutdown
        Assert.Contains("second", File.ReadAllText(File_));

        var again = Create();                                         // next start
        Assert.Equal(new[] { "second", "first" }, again.Recent.Select(r => r.ProcessName));
    }

    [Fact]
    public void ADamagedFile_MeansAnEmptyList_AndClearForgetsEverything()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(File_, "{ not json");

        var recent = Create();
        Assert.Empty(recent.Recent);

        recent.Record("obs64", "t");
        recent.Clear();
        Assert.Empty(recent.Recent);
        Assert.Empty(Create().Recent);
    }

    [Fact]
    public void ANameThatIsEmptyOrAbsurd_IsIgnored_AndAFailingLookupKeepsTheApp()
    {
        var recent = new RecentAppsService(File_, () => _now, _ => throw new InvalidOperationException("protected"));
        recent.Record("", "t");
        recent.Record("   ", "t");
        recent.Record(new string('a', 300), "t");
        Assert.Empty(recent.Recent);

        recent.Record("guarded", "t");
        Assert.Null(Assert.Single(recent.Recent).ExePath);            // seen, only the path could not be read
    }
}
