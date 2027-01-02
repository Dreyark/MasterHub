using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Api;
using MasterHub.Core.Api.Client;
using MasterHub.Core.SystemControl;

namespace MasterHub.Cli;

/// <summary><c>virtual</c>: presses, turns and looks at the virtual deck of the test copy. It always talks to the test copy, never to the app in use.</summary>
public sealed partial class CliRunner
{
    private const string VirtualUsage = "Usage: masterhub-cli virtual <status | screen FILE.png | press CONTROL [--ms N] | turn CONTROL STEPS [--fast] | slide 1-5 0-100 | "
                                        + "off MODULE | on MODULE | upright | flat>. CONTROL is 1-15 for a key, knob1-knob3, roller1, roller2 or dial.";

    private static readonly HashSet<string> VirtualOptions = new(StringComparer.OrdinalIgnoreCase) { "ms" };
    private static readonly HashSet<string> VirtualFlags = new(StringComparer.OrdinalIgnoreCase) { "fast", "json" };

    private async Task<int> VirtualAsync(List<string> rest, TextWriter output, TextWriter error, CancellationToken ct)
    {
        var args = Parse(rest, VirtualOptions, VirtualFlags, error);
        if (args == null) return Failed;
        if (!TryNumber(args, "ms", out int? ms, error)) return Failed;
        var words = args.Positionals;
        string what = words.Count == 0 ? "" : words[0].ToLowerInvariant();

        Func<ILocalApiClient, Task<VirtualDone>>? act = (what, words.Count) switch
        {
            ("press", 2) when ControlId(words[1]) is { } button => c => c.PressVirtualAsync(new VirtualPressRequest { Control = button, Ms = ms }, ct),
            ("turn", 3) when ControlId(words[1]) is { } wheel && int.TryParse(words[2], out int steps) =>
                c => c.TurnVirtualAsync(new VirtualTurnRequest { Control = wheel, Steps = steps, Fast = args.Has("fast") }, ct),
            ("slide", 3) when int.TryParse(words[1], out int fader) && int.TryParse(words[2], out int value) =>
                c => c.SlideVirtualAsync(new VirtualSlideRequest { Control = $"faders.{fader - 1}", Value = value }, ct),
            ("off" or "on", 2) => c => c.AttachVirtualAsync(new VirtualAttachRequest { Module = words[1], Attached = what == "on" }, ct),
            ("upright" or "flat", 1) => c => c.TiltVirtualAsync(new VirtualTiltRequest { Upright = what == "upright" }, ct),
            _ => null
        };
        if (act == null && !(what == "status" && words.Count == 1) && !(what == "screen" && words.Count == 2)) return Fail(error, VirtualUsage);

        try
        {
            using var client = _connectTestCopy();
            if (what == "status") return PrintVirtual(await client.GetVirtualDeckAsync(ct), args.Has("json"), output);
            if (what == "screen")
            {
                var screen = await client.GetVirtualScreenAsync(ct);
                string file = Path.GetFullPath(words[1]);
                await File.WriteAllBytesAsync(file, Convert.FromBase64String(screen.Data), ct);
                output.WriteLine(file);
                return Ok;
            }

            var done = await act!(client);
            output.WriteLine($"Done: {string.Join(' ', words)}.");
            if (done.Asleep) error.WriteLine("warning: the deck sleeps or is paused, so the app does not listen to it.");
            return Ok;
        }
        catch (MasterHubNotRunningException)
        {
            return Fail(error, $"The test copy is not running. Start MasterHub with {TestCopy.Argument} first.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Fail(error, "The picture could not be saved: " + ex.Message);
        }
    }

    /// <summary>What a person says (<c>7</c>, <c>knob2</c>, <c>dial</c>) as the API names it; numbers count from 1 here and from 0 there.</summary>
    private static string? ControlId(string word)
    {
        word = word.ToLowerInvariant();
        if (word == "dial") return word;
        foreach (string kind in new[] { "", "key", "knob", "roller" })
        {
            if (!word.StartsWith(kind, StringComparison.Ordinal) || !int.TryParse(word[kind.Length..], out int number) || number < 1) continue;
            return $"{(kind.Length == 0 ? "key" : kind)}s.{number - 1}";
        }
        return null;
    }

    private static int PrintVirtual(VirtualDeckInfo deck, bool json, TextWriter output)
    {
        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(deck, ApiJson.Options));
            return Ok;
        }

        output.WriteLine($"Virtual deck, {(deck.Upright ? "upright" : "flat")}{(deck.Paused ? ", paused" : deck.Asleep ? ", asleep" : "")}");
        foreach (var m in deck.Modules)
        {
            var facts = new List<string> { m.Connected ? "connected" : m.Attached ? "on the base, not connected" : "taken off" };
            if (m.Backlight != null) facts.Add($"backlight {m.Backlight}%, {m.Pictures} pictures{(m.BrokenPictures > 0 ? $", {m.BrokenPictures} broken" : "")}");
            if (m.Lights.Count > 0) facts.Add("lights " + string.Join(", ", m.Lights));
            if (m.Name == "faders") facts.Add("at " + string.Join(" ", deck.Faders.Select(f => f.ToString())));
            output.WriteLine($"  {m.Name,-8}{string.Join("; ", facts)}");
        }
        return Ok;
    }
}
