using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MasterHub.Core.Api.Client;

namespace MasterHub.Core.Diagnostics;

/// <summary>Everything a problem report is built from. Only what is listed here can get into the report.</summary>
public sealed record ReportInput
{
    public string AppVersion { get; init; } = "";
    public string Os { get; init; } = "";
    public string Runtime { get; init; } = "";
    public DateTime CreatedUtc { get; init; }
    public IReadOnlyList<ModuleStatus> Modules { get; init; } = [];
    public IReadOnlyList<DoctorCheck> Checks { get; init; } = [];
    public IReadOnlyList<(string Name, string Value)> Settings { get; init; } = [];
    public IReadOnlyList<string> Plugins { get; init; } = [];
    public IReadOnlyList<JournalNote> Notes { get; init; } = [];
    public IReadOnlyList<JournalCounter> Counters { get; init; } = [];
    public IReadOnlyList<(DateTime At, string Text)> Log { get; init; } = [];
}

/// <summary>
/// The text behind "Copy report" (T-29): English, plain text, and redacted as a whole, so nothing added later can slip
/// past the redaction. Profiles, keys, labels and song titles are never part of it.
/// </summary>
public static class DiagnosticsReport
{
    public const int LogLines = 120;

    public static string Build(ReportInput input, ReportRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(redactor);
        var inv = CultureInfo.InvariantCulture;
        var text = new StringBuilder();

        text.AppendLine("MasterHub problem report");
        text.AppendLine(inv, $"Created: {input.CreatedUtc:yyyy-MM-dd HH:mm:ss} UTC");
        text.AppendLine(inv, $"App: {input.AppVersion}");
        text.AppendLine(inv, $"System: {input.Os}");
        text.AppendLine(inv, $"Runtime: {input.Runtime}");

        Section(text, "Modules");
        foreach (var m in input.Modules)
            text.AppendLine(inv, $"{m.Module}: {(m.Connected ? "connected " + ReportRedactor.ShortSerial(m.Serial) : "not connected")}");

        Section(text, "Self-checks");
        foreach (var c in input.Checks)
            text.AppendLine(inv, $"[{c.Status}] {c.Title}{(string.IsNullOrEmpty(c.Detail) ? "" : ": " + c.Detail)}");

        Section(text, "Settings");
        foreach (var (name, value) in input.Settings) text.AppendLine(inv, $"{name}: {value}");

        Section(text, "Plugins");
        if (input.Plugins.Count == 0) text.AppendLine("(none)");
        foreach (string plugin in input.Plugins) text.AppendLine(plugin);

        Section(text, "Hardware, last hour");
        if (input.Notes.Count == 0) text.AppendLine("(nothing happened)");
        foreach (var n in input.Notes)
            text.AppendLine(inv, $"{n.Last:HH:mm:ss} {n.Module} {n.Kind}{(n.Detail.Length == 0 ? "" : " (" + n.Detail + ")")}{(n.Count > 1 ? $" ×{n.Count} since {n.First:HH:mm:ss}" : "")}");

        Section(text, "Counts since start");
        foreach (var c in input.Counters) text.AppendLine(inv, $"{c.Module} {c.Kind}: {c.Count}");

        Section(text, "End of the log");
        foreach (var (at, line) in input.Log.TakeLast(LogLines)) text.AppendLine(inv, $"{at:HH:mm:ss} {line}");

        return redactor.Redact(text.ToString());
    }

    private static void Section(StringBuilder text, string title)
    {
        text.AppendLine();
        text.AppendLine("## " + title);
    }
}
