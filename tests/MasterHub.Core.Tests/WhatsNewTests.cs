using MasterHub.Core.Updates;

namespace MasterHub.Core.Tests;

/// <summary>T-32: "What's new" - reading the changelog, and when it is shown.</summary>
public sealed class WhatsNewTests
{
    private const string Log = """
        # Changelog

        ## [Unreleased]

        ### Added
        - Something not released yet.

        ## [0.1.4] - 2026-11-15

        ### Fixed
        - The checks run one at a time and a failed run is tried again,
          so a slow machine no longer blocks a release.

        ### Changed
        - Releases come as an installer.

        ## [0.1.1] - 2026-11-14

        Same application as 0.1.0, released from the commit whose checks all pass.

        ### Fixed
        - A timing-dependent test.

        ## [0.1.0] - 2026-11-13

        First public release.

        ### Added
        - Everything.
        """;

    private static IReadOnlyList<ChangelogEntry> Entries => ChangelogParser.Parse(Log);

    [Fact]
    public void TheChangelog_IsReadIntoReleases_AndUnreleasedIsNotOne()
    {
        var entries = Entries;

        Assert.Equal(new[] { "0.1.4", "0.1.1", "0.1.0" }, entries.Select(e => e.Version.ToString()));
        Assert.Equal("2026-11-15", entries[0].Date);
        Assert.Equal(new[] { "Fixed", "Changed" }, entries[0].Groups.Select(g => g.Title));
        Assert.Equal("The checks run one at a time and a failed run is tried again, so a slow machine no longer blocks a release.", entries[0].Groups[0].Items.Single());   // a point continued on the next line
        Assert.Equal("Same application as 0.1.0, released from the commit whose checks all pass.", entries[1].Intro);
        Assert.DoesNotContain(entries.SelectMany(e => e.Groups).SelectMany(g => g.Items), i => i.Contains("not released yet"));
    }

    [Fact]
    public void NothingOrNonsense_GivesNoReleases()
    {
        Assert.Empty(ChangelogParser.Parse(null));
        Assert.Empty(ChangelogParser.Parse(""));
        Assert.Empty(ChangelogParser.Parse("just some text\n- a point with no release"));
        Assert.Empty(ChangelogParser.Parse("## [1.0.0] - 2026-01-01\n\n"));          // a heading with nothing under it says nothing
    }

    [Fact]
    public void AFirstRun_OnlyWritesTheVersionDown()
    {
        var decision = WhatsNew.Decide(Entries, new Version(0, 1, 4, 0), "");

        Assert.Empty(decision.Show);                  // a new install is not an update
        Assert.True(decision.RememberNow);
        Assert.True(WhatsNew.Decide(Entries, new Version(0, 1, 4), "not a version").RememberNow);
    }

    [Fact]
    public void AfterAnUpdate_TheReleasesSinceTheLastSeenVersionAreShown_NewestFirst()
    {
        var decision = WhatsNew.Decide(Entries, new Version(0, 1, 4, 0), "0.1.0");

        Assert.Equal(new[] { "0.1.4", "0.1.1" }, decision.Show.Select(e => e.Version.ToString()));
        Assert.False(decision.RememberNow);           // remembered only once it was really shown

        Assert.Equal(new[] { "0.1.4" }, WhatsNew.Decide(Entries, new Version(0, 1, 4), "0.1.1").Show.Select(e => e.Version.ToString()));
    }

    [Fact]
    public void TheSameVersionAgain_ShowsNothing_AndAReleaseWithNothingWrittenForItIsJustRemembered()
    {
        var same = WhatsNew.Decide(Entries, new Version(0, 1, 4), "0.1.4");
        Assert.Empty(same.Show);
        Assert.False(same.RememberNow);

        var noNotes = WhatsNew.Decide(Entries, new Version(0, 2, 0), "0.1.4");       // 0.2.0 is not in the changelog
        Assert.Empty(noNotes.Show);
        Assert.True(noNotes.RememberNow);

        var downgrade = WhatsNew.Decide(Entries, new Version(0, 1, 1), "0.1.4");
        Assert.Empty(downgrade.Show);
        Assert.True(downgrade.RememberNow);           // so a later update is measured from here
    }

    [Fact]
    public void NoMoreThanFiveReleasesAreShown()
    {
        string log = string.Join("\n\n", Enumerable.Range(1, 9).Select(i => $"## [0.{i}.0] - 2026-01-0{i}\n\n### Added\n- Change {i}."));

        var decision = WhatsNew.Decide(ChangelogParser.Parse(log), new Version(0, 9, 0), "0.0.1");

        Assert.Equal(WhatsNew.MaxReleases, decision.Show.Count);
        Assert.Equal("0.9.0", decision.Show[0].Version.ToString());
    }

    [Fact]
    public void TheChangelogOfTheProgram_IsBuiltIn_AndHasAReleaseForTheRunningVersionOrOlder()
    {
        string text = ChangelogResource.Read();

        Assert.Contains("# Changelog", text);
        var entries = ChangelogParser.Parse(text);
        Assert.NotEmpty(entries);
        Assert.All(entries, e => Assert.False(e.IsEmpty));
    }
}
