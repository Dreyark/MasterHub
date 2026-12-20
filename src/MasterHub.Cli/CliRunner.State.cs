using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Status;

namespace MasterHub.Cli;

/// <summary><c>app-state</c>: a script or a build says what it is doing; an "App status" key shows it (T-25).</summary>
public sealed partial class CliRunner
{
    private static readonly HashSet<string> AppStateOptions = new(StringComparer.OrdinalIgnoreCase) { "id", "label", "text", "value" };
    private const string AppStateUsage =
        "Usage: masterhub-cli app-state SOURCE STATE [--id ID] [--label T] [--text T] [--value V]  |  masterhub-cli app-state SOURCE --clear";

    private async Task<int> AppStateAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, AppStateOptions, ClearFlag, error);
        if (args == null) return Failed;

        bool clear = args.Has("clear");
        if (clear ? args.Positionals.Count != 1 || args.Values.Count > 0 : args.Positionals.Count != 2) return Fail(error, AppStateUsage);

        // one item of the source at a time: two jobs of one script must not remove each other
        var request = new StateRequest { Source = args.Positionals[0], Merge = !clear };
        if (!clear)
        {
            request.Items.Add(new StateItemRequest
            {
                Id = args.Value("id") ?? "main",
                State = args.Positionals[1],
                Label = args.Value("label"),
                Text = args.Value("text"),
                Value = args.Value("value")
            });
        }

        using var client = _connect();
        await client.PostStateAsync(request, ct);
        output.WriteLine(clear ? $"{args.Positionals[0]}: cleared." : $"{args.Positionals[0]}: {args.Positionals[1]}.");
        return Ok;
    }
}
