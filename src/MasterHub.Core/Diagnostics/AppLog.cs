using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace MasterHub.Core.Diagnostics;

/// <summary>
/// The app's own log lines (autostart, outbound calls, …) for the Logs page. Lines written before the page exists are
/// kept in a small ring buffer and shown when it opens; nothing is written to disk here.
/// </summary>
public static class AppLog
{
    public const int Capacity = 200;

    private static readonly object _lock = new();
    private static readonly Queue<(DateTime At, string Text)> _recent = new();

    /// <summary>Raised for every new line (on the writer's thread).</summary>
    public static event Action<DateTime, string>? Written;

    public static void Write(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var at = DateTime.Now;
        lock (_lock)
        {
            _recent.Enqueue((at, text));
            while (_recent.Count > Capacity) _recent.Dequeue();
        }
        System.Diagnostics.Debug.WriteLine(text);
        try
        {
            Written?.Invoke(at, text);
        }
        catch
        {
            // a broken listener must not break the writer
        }
    }

    private static readonly ConcurrentDictionary<(string File, int Line), byte> _noted = new();

    /// <summary>
    /// An error the app carries on from (ROADMAP B-04): one line saying what kind and where, once per place in the code for
    /// each run, so that a loop cannot flood the log. The message is left out on purpose: it may name files or addresses.
    /// </summary>
    public static void Ignored(Exception error, [CallerFilePath] string file = "", [CallerMemberName] string member = "",
        [CallerLineNumber] int line = 0)
    {
        if (error is OperationCanceledException || !_noted.TryAdd((file, line), 0)) return;
        Write($"[Ignored] {error.GetType().Name} in {Path.GetFileNameWithoutExtension(file)}.{member} (line {line})");
    }

    /// <summary>The lines kept so far, oldest first.</summary>
    public static IReadOnlyList<(DateTime At, string Text)> Recent()
    {
        lock (_lock) return _recent.ToList();
    }

    /// <summary>For tests.</summary>
    internal static void Clear()
    {
        lock (_lock) _recent.Clear();
        _noted.Clear();
    }
}
