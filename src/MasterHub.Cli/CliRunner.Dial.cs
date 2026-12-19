using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;

namespace MasterHub.Cli;

/// <summary><c>notify</c>, <c>status-set</c> and <c>ask</c>: talking to the person at the deck (T-19).</summary>
public sealed partial class CliRunner
{
    private static readonly HashSet<string> NotifyOptions = new(StringComparer.OrdinalIgnoreCase) { "title", "color", "seconds" };
    private static readonly HashSet<string> StatusOptions = new(StringComparer.OrdinalIgnoreCase) { "title", "color" };
    private static readonly HashSet<string> ClearFlag = new(StringComparer.OrdinalIgnoreCase) { "clear" };
    private static readonly HashSet<string> AskOptions = new(StringComparer.OrdinalIgnoreCase) { "timeout", "color" };

    private static readonly TimeSpan AskPoll = TimeSpan.FromMilliseconds(400);

    private async Task<int> NotifyAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, NotifyOptions, NoOptions, error);
        if (args == null) return Failed;
        if (args.Positionals.Count != 1) return Fail(error, "Usage: masterhub-cli notify TEXT [--title T] [--color #rrggbb] [--seconds N]");
        if (!TryNumber(args, "seconds", out int? seconds, error)) return Failed;

        using var client = _connect();
        await client.NotifyAsync(new DialMessageRequest { Text = args.Positionals[0], Title = args.Value("title"), Color = args.Value("color"), Seconds = seconds }, ct);
        output.WriteLine("The message is on the deck.");
        return Ok;
    }

    private async Task<int> StatusSetAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, StatusOptions, ClearFlag, error);
        if (args == null) return Failed;

        bool clear = args.Has("clear");
        if (clear ? args.Positionals.Count > 0 || args.Values.Count > 0 : args.Positionals.Count != 1)
            return Fail(error, "Usage: masterhub-cli status-set TEXT [--title T] [--color #rrggbb]  |  masterhub-cli status-set --clear");

        using var client = _connect();
        await client.SetDialStatusAsync(new DialMessageRequest
        {
            Clear = clear,
            Text = clear ? null : args.Positionals[0],
            Title = args.Value("title"),
            Color = args.Value("color")
        }, ct);
        output.WriteLine(clear ? "The status is off the deck." : "The status is on the deck.");
        return Ok;
    }

    /// <summary>Prints only the answer, so a script can use it; no answer is exit code 1.</summary>
    private async Task<int> AskAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, AskOptions, NoOptions, error);
        if (args == null) return Failed;
        if (args.Positionals.Count < 2) return Fail(error, "Usage: masterhub-cli ask QUESTION ANSWER... [--timeout N] [--color #rrggbb]");
        if (!TryNumber(args, "timeout", out int? timeout, error)) return Failed;

        using var client = _connect();
        var result = await client.AskAsync(new AskRequest
        {
            Question = args.Positionals[0],
            Answers = args.Positionals.GetRange(1, args.Positionals.Count - 1),
            Color = args.Value("color"),
            TimeoutSeconds = timeout
        }, ct);

        while (result.State == "pending")   // the app ends the question itself when its time is up
        {
            await Task.Delay(AskPoll, ct);
            result = await client.GetAskAsync(result.Id, ct);
        }

        if (result.State != "answered") return Fail(error, result.State == "dismissed" ? "The question was dismissed." : "Nobody answered in time.");
        output.WriteLine(result.Answer);
        return Ok;
    }

    private static bool TryNumber(CliArguments args, string name, out int? number, TextWriter error)
    {
        number = null;
        if (args.Value(name) is not { } text) return true;
        if (int.TryParse(text, out int parsed)) { number = parsed; return true; }
        Fail(error, $"--{name} must be a number, not \"{text}\".");
        return false;
    }
}
