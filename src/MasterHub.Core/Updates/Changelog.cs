using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace MasterHub.Core.Updates;

/// <summary>One heading of a release ("Added", "Fixed", …) with its bullet points.</summary>
public sealed record ChangelogGroup(string Title, IReadOnlyList<string> Items);

/// <summary>One released version of the changelog.</summary>
/// <param name="Intro">A sentence before the first heading (e.g. "Same application as 0.1.0"), or empty.</param>
public sealed record ChangelogEntry(Version Version, string Date, string Intro, IReadOnlyList<ChangelogGroup> Groups)
{
    public bool IsEmpty => Intro.Length == 0 && Groups.Count == 0;
}

/// <summary>Reads <c>CHANGELOG.md</c> (Keep a Changelog): <c>## [x.y.z] - date</c>, <c>### Added</c>, <c>- point</c>. The "Unreleased" part is not a release and is skipped.</summary>
public static partial class ChangelogParser
{
    [GeneratedRegex(@"^##\s+\[(?<v>\d+(?:\.\d+){1,3})\](?:\s*-\s*(?<d>.+))?\s*$")]
    private static partial Regex VersionHeading();

    public static IReadOnlyList<ChangelogEntry> Parse(string? markdown)
    {
        var entries = new List<ChangelogEntry>();
        if (string.IsNullOrWhiteSpace(markdown)) return entries;

        Version? version = null;
        string date = "", intro = "";
        var groups = new List<ChangelogGroup>();
        string? groupTitle = null;
        var items = new List<string>();

        void FlushGroup()
        {
            if (groupTitle != null && items.Count > 0) groups.Add(new ChangelogGroup(groupTitle, items.ToList()));
            groupTitle = null;
            items.Clear();
        }

        void FlushEntry()
        {
            FlushGroup();
            if (version != null)
            {
                var entry = new ChangelogEntry(version, date, intro, groups.ToList());
                if (!entry.IsEmpty) entries.Add(entry);
            }
            version = null; date = ""; intro = ""; groups.Clear();
        }

        foreach (string raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.TrimEnd();

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushEntry();
                var m = VersionHeading().Match(line);
                if (m.Success && Version.TryParse(m.Groups["v"].Value, out var v)) { version = Normalize(v); date = m.Groups["d"].Value.Trim(); }
                continue;   // "Unreleased" (or anything else) leaves version == null: its lines are skipped
            }

            if (version == null) continue;

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                FlushGroup();
                groupTitle = line[4..].Trim();
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) && groupTitle != null)
            {
                items.Add(line[2..].Trim());
            }
            else if (line.StartsWith("  ", StringComparison.Ordinal) && items.Count > 0 && line.Trim().Length > 0)
            {
                items[^1] += " " + line.Trim();   // a point continued on the next line
            }
            else if (groupTitle == null && line.Trim().Length > 0)
            {
                intro = intro.Length == 0 ? line.Trim() : intro + " " + line.Trim();
            }
        }

        FlushEntry();
        return entries;
    }

    /// <summary>Versions are compared as major.minor.build: the changelog has three parts, an assembly has four.</summary>
    public static Version Normalize(Version v) => new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));
}

/// <summary>What the "What's new" window shows after an update, and when it is remembered as seen.</summary>
/// <param name="Show">The releases to show, newest first (empty = nothing to show).</param>
/// <param name="RememberNow">Nothing is shown, but the running version should be written down (first run, nothing to say, a downgrade).</param>
public sealed record WhatsNewDecision(IReadOnlyList<ChangelogEntry> Show, bool RememberNow);

public static class WhatsNew
{
    public const int MaxReleases = 5;

    /// <summary>
    /// A new install is not an update, so the first run only writes the version down. After an update the releases newer than the last seen
    /// version, up to the running one, are shown once; a version with nothing written for it shows nothing.
    /// </summary>
    public static WhatsNewDecision Decide(IReadOnlyList<ChangelogEntry> entries, Version running, string? seenText)
    {
        var current = ChangelogParser.Normalize(running);
        if (string.IsNullOrWhiteSpace(seenText) || !Version.TryParse(seenText, out var parsed))
            return new WhatsNewDecision(Array.Empty<ChangelogEntry>(), RememberNow: true);

        var seen = ChangelogParser.Normalize(parsed);
        if (current <= seen)
            return new WhatsNewDecision(Array.Empty<ChangelogEntry>(), RememberNow: current != seen);

        var news = entries.Where(e => e.Version > seen && e.Version <= current).OrderByDescending(e => e.Version).Take(MaxReleases).ToList();
        return new WhatsNewDecision(news, RememberNow: news.Count == 0);
    }
}

/// <summary>The changelog that is built into the program, so "What's new" needs no network.</summary>
public static class ChangelogResource
{
    public const string Name = "MasterHub.Core.CHANGELOG.md";

    public static string Read()
    {
        using var stream = typeof(ChangelogResource).Assembly.GetManifestResourceStream(Name);
        if (stream == null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
