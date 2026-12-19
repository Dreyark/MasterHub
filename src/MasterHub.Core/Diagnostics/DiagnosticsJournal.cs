using System;
using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

public enum JournalKind
{
    Attached = 0,
    Gone = 1,
    NotAnswering = 2,
    PictureFailed = 3,
    LightsFailed = 4
}

/// <summary>One line of the hardware journal; identical lines that repeat are one note with a count.</summary>
public sealed record JournalNote(MasterHubModuleType Module, JournalKind Kind, string Detail, DateTime First, DateTime Last, int Count);

/// <summary>How often something happened to a module since the app started.</summary>
public sealed record JournalCounter(MasterHubModuleType Module, JournalKind Kind, long Count);

/// <summary>
/// What happened to the hardware in the last hour (T-29): attached, gone, not answering, failed pictures and lights.
/// At most <see cref="MaxNotes"/> notes are kept; the counters are separate, so a flood of failed pictures pushes old
/// notes out of the list but not out of the counts. Nothing is written to disk.
/// </summary>
public sealed class DiagnosticsJournal
{
    public const int MaxNotes = 300;
    public static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);

    /// <summary>A module reports "attached" twice while the app starts; two within this time are one.</summary>
    public static readonly TimeSpan SameAttach = TimeSpan.FromSeconds(2);

    private readonly object _lock = new();
    private readonly List<JournalNote> _notes = new();
    private readonly Dictionary<(MasterHubModuleType, JournalKind), long> _counts = new();
    private readonly TimeProvider _time;

    public DiagnosticsJournal(TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Raised after every note (on the writer's thread).</summary>
    public event Action? Changed;

    public void Add(MasterHubModuleType module, JournalKind kind, string detail = "")
    {
        var now = _time.GetLocalNow().DateTime;
        lock (_lock)
        {
            int last = _notes.FindLastIndex(n => n.Module == module);
            var previous = last >= 0 ? _notes[last] : null;
            bool same = previous != null && previous.Kind == kind && previous.Detail == detail;

            if (same && kind == JournalKind.Attached && now - previous!.Last <= SameAttach) return;

            _counts[(module, kind)] = _counts.GetValueOrDefault((module, kind)) + 1;

            if (same)
            {
                _notes.RemoveAt(last);
                _notes.Add(previous! with { Last = now, Count = previous.Count + 1 });
            }
            else
            {
                _notes.Add(new JournalNote(module, kind, detail, now, now, 1));
            }

            Prune(now);
        }

        Changed?.Invoke();
    }

    private void Prune(DateTime now)
    {
        _notes.RemoveAll(n => now - n.Last > KeepFor);
        if (_notes.Count > MaxNotes) _notes.RemoveRange(0, _notes.Count - MaxNotes);
    }

    /// <summary>The notes of the last hour, oldest first.</summary>
    public IReadOnlyList<JournalNote> Notes()
    {
        lock (_lock)
        {
            Prune(_time.GetLocalNow().DateTime);
            return _notes.ToList();
        }
    }

    public IReadOnlyList<JournalCounter> Counters()
    {
        lock (_lock)
        {
            return _counts.Select(c => new JournalCounter(c.Key.Item1, c.Key.Item2, c.Value))
                .OrderBy(c => c.Module).ThenBy(c => c.Kind).ToList();
        }
    }
}
