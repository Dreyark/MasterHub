using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;

namespace MasterHub.Cli;

/// <summary><c>scene</c>: the living deck behind the keys (T-23). The names and limits are checked by the app, which answers with the right ones.</summary>
public sealed partial class CliRunner
{
    private static readonly HashSet<string> SceneOptions = new(StringComparer.OrdinalIgnoreCase)
        { "color", "speed", "density", "ripples", "lights", "load", "cover", "preset", "page", "profile" };

    private const string SceneUsage = "Usage: masterhub-cli scene <aurora | rain | snow | fireflies | embers | waves | stars | off> [--preset NAME] [--color #rrggbb|none] "
                                      + "[--speed N] [--density N] [--ripples on|off] [--lights on|off] [--load on|off] [--cover on|off] [--page N] [--profile NAME]";

    private async Task<int> SceneAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, SceneOptions, NoOptions, error);
        if (args == null) return Failed;
        if (args.Positionals.Count > 1 || (args.Positionals.Count == 0 && args.Values.Count == 0)) return Fail(error, SceneUsage);

        if (!TryNumber(args, "speed", out int? speed, error) || !TryNumber(args, "density", out int? density, error) ||
            !TryNumber(args, "page", out int? page, error) ||
            !TrySwitch(args, "ripples", out bool? ripples, error) || !TrySwitch(args, "lights", out bool? lights, error) ||
            !TrySwitch(args, "load", out bool? load, error) || !TrySwitch(args, "cover", out bool? cover, error)) return Failed;

        string? kind = args.Positionals.Count == 1 ? args.Positionals[0] : null;
        bool off = string.Equals(kind, "off", StringComparison.OrdinalIgnoreCase);

        using var client = _connect();
        var target = await TargetProfileAsync(client, args, error, ct);
        if (target == null) return Failed;

        var result = await client.SetSceneAsync(target.Id, new SceneRequest
        {
            Clear = off,
            Kind = off ? null : kind,
            Preset = args.Value("preset"),
            Color = args.Value("color"),
            Speed = speed,
            Density = density,
            Ripples = ripples,
            LightsFollow = lights,
            FollowsLoad = load,
            FollowsCover = cover,
            Page = page
        }, ct);

        string where = page == null ? $"\"{target.Name}\"" : $"page {page} of \"{target.Name}\"";
        output.WriteLine(off
            ? result.Pages == 0 ? $"There was no scene on {where}." : $"The scene is off {where}."
            : $"The scene of {where} was updated.");
        return Ok;
    }

    private static bool TrySwitch(CliArguments args, string name, out bool? value, TextWriter error)
    {
        value = args.Value(name)?.ToLowerInvariant() switch { "on" => true, "off" => false, _ => null };
        if (value != null || !args.Has(name)) return true;
        Fail(error, $"--{name} is on or off, not \"{args.Value(name)}\".");
        return false;
    }
}
