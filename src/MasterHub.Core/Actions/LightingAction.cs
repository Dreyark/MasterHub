using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MasterHub.Core.Devices;

namespace MasterHub.Core.Actions;

/// <summary>Which lights a "Lighting effect" key (T-18) addresses. The roller module has no LEDs and single LEDs cannot be addressed, so these are all there is.</summary>
public enum LightingTarget
{
    All = 0,
    Knobs = 1,
    Faders = 2,
    Base = 3
}

/// <summary>What a "Lighting effect" key does.</summary>
/// <param name="Effect">The effect, or <c>null</c> = give the target back to the profile ("the profile's own").</param>
/// <param name="ColorHex"><c>#rrggbb</c>, or <c>null</c> when the key names none.</param>
/// <param name="Speed">Effect speed 0–100, or <c>null</c> to leave it as it is.</param>
public sealed record LightingCommand(LightingTarget Target, LedEffect? Effect, string? ColorHex, int? Speed)
{
    public bool IsRevert => Effect == null;
}

/// <summary>
/// The parameter of a "Lighting effect" action: <c>target:effect[:#rrggbb][:speed]</c>, e.g. <c>base:breathing:#ff0000:60</c>,
/// <c>knobs:rainbow</c>, <c>all:profile</c>. The target is <c>all</c>, <c>knobs</c>, <c>faders</c> or <c>base</c>; the effect is a
/// <see cref="LedEffect"/> name (also <c>off</c>), or <c>profile</c> to give the lights back to the profile. Colour and speed may come in any order.
/// </summary>
public static partial class LightingAction
{
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColorRegex();

    /// <summary>The effects whose look depends on one colour: without a colour on the key they are shown white rather than in whatever the lights were set to (often black).</summary>
    public static bool NeedsColor(LedEffect effect) => effect is LedEffect.Static or LedEffect.Breathing or LedEffect.Strobe;

    /// <summary>Why a parameter is not understood, or <c>null</c> when it is fine. The message is for the person (or assistant) who typed it.</summary>
    public static string? Problem(string? parameter)
    {
        Parse(parameter, out string? problem);
        return problem;
    }

    public static LightingCommand? Parse(string? parameter) => Parse(parameter, out _);

    public static LightingCommand? Parse(string? parameter, out string? problem)
    {
        problem = null;
        string[] parts = (parameter ?? "").Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length < 2 || parts[0].Length == 0)
        {
            problem = "expected 'target:effect[:#rrggbb][:speed]', e.g. 'base:breathing:#ff0000' or 'all:profile'.";
            return null;
        }

        if (!Enum.TryParse<LightingTarget>(parts[0], ignoreCase: true, out var target) || !Enum.IsDefined(target) || int.TryParse(parts[0], out _))
        {
            problem = $"the target '{parts[0]}' is not one of {string.Join(", ", Enum.GetNames<LightingTarget>().Select(n => n.ToLowerInvariant()))}.";
            return null;
        }

        string effectText = parts[1];
        LedEffect? effect;
        if (effectText.Equals("profile", StringComparison.OrdinalIgnoreCase)) effect = null;
        else if (effectText.Equals("off", StringComparison.OrdinalIgnoreCase)) effect = LedEffect.Disable;
        else if (Enum.TryParse<LedEffect>(effectText, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) && !int.TryParse(effectText, out _)) effect = parsed;
        else
        {
            problem = $"the effect '{effectText}' is not one of profile, off, {string.Join(", ", Enum.GetNames<LedEffect>().Where(n => n != nameof(LedEffect.Disable)).Select(n => n.ToLowerInvariant()))}.";
            return null;
        }

        string? color = null;
        int? speed = null;
        foreach (string extra in parts.Skip(2))
        {
            if (extra.Length == 0) continue;
            if (ColorRegex().IsMatch(extra) && color == null) color = extra.ToUpperInvariant();
            else if (int.TryParse(extra, NumberStyles.None, CultureInfo.InvariantCulture, out int s) && speed == null && s is >= 0 and <= 100) speed = s;
            else
            {
                problem = $"'{extra}' is neither a colour (#rrggbb) nor a speed (0-100), or it is given twice.";
                return null;
            }
        }

        if (effect == null && (color != null || speed != null))
        {
            problem = "'profile' gives the lights back to the profile and takes no colour or speed.";
            return null;
        }

        return new LightingCommand(target, effect, color, speed);
    }

    /// <summary>The parameter text for a command (the editor and the tests build parameters with it).</summary>
    public static string Format(LightingCommand c)
    {
        var sb = new StringBuilder(c.Target.ToString().ToLowerInvariant()).Append(':').Append(c.Effect == null ? "profile" : c.Effect == LedEffect.Disable ? "off" : c.Effect.Value.ToString().ToLowerInvariant());
        if (c.ColorHex != null) sb.Append(':').Append(c.ColorHex.ToLowerInvariant());
        if (c.Speed != null) sb.Append(':').Append(c.Speed.Value.ToString(CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}
