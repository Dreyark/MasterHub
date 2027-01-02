using System;
using MasterHub.Core.Profiles;

namespace MasterHub.Core.Api;

/// <summary>
/// The <c>style</c> of a key in an API change (T-21): what is left out stays as it is. Names instead of numbers, so a wrong one
/// can be answered with the list of the right ones.
/// </summary>
public sealed class KeyStyleChange
{
    /// <summary><c>Flat</c>, <c>Gradient</c>, <c>Glass</c> or <c>Outline</c>.</summary>
    public string? Background { get; set; }

    /// <summary><c>None</c>, <c>Dots</c>, <c>Stripes</c>, <c>Grid</c> or <c>Checks</c>.</summary>
    public string? Pattern { get; set; }

    /// <summary><c>#rrggbb</c> of a ring around the key, or <c>none</c> to take it off.</summary>
    public string? Frame { get; set; }

    /// <summary>At most three characters in the corner; an empty text takes the badge off.</summary>
    public string? Badge { get; set; }

    public string? BadgeColor { get; set; }

    /// <summary><c>None</c>, <c>Pulse</c>, <c>Shine</c> or <c>Glow</c>.</summary>
    public string? Motion { get; set; }

    /// <summary><c>None</c>, <c>Film</c>, <c>Glitch</c> or <c>Neon</c>.</summary>
    public string? Effect { get; set; }

    /// <summary>The picture is shown left-to-right reversed.</summary>
    public bool? Mirror { get; set; }

    internal bool IsEmpty => Background == null && Pattern == null && Frame == null && Badge == null && BadgeColor == null && Motion == null && Effect == null && Mirror == null;

    internal static bool IsNone(string? text) => string.Equals(text, "none", StringComparison.OrdinalIgnoreCase);

    /// <summary>The style after this (validated) change; <c>null</c> when nothing of it is left.</summary>
    internal KeyStyleModel? ApplyTo(KeyStyleModel? current)
    {
        var style = current?.Clone() ?? new KeyStyleModel();
        if (Background != null) style.Background = Enum.Parse<KeyBackgroundStyle>(Background, ignoreCase: true);
        if (Pattern != null) style.Pattern = Enum.Parse<KeyPatternKind>(Pattern, ignoreCase: true);
        if (Motion != null) style.Motion = Enum.Parse<KeyMotionKind>(Motion, ignoreCase: true);
        if (Effect != null) style.Effect = Enum.Parse<KeyEffectKind>(Effect, ignoreCase: true);
        if (Frame != null) style.FrameColorHex = IsNone(Frame) ? "" : Frame;
        if (Badge != null) style.BadgeText = KeyStyleModel.Badge(Badge);
        if (BadgeColor != null) style.BadgeColorHex = BadgeColor;
        if (Mirror is { } mirror) style.MirrorPicture = mirror;
        return style.IsDefault ? null : style;
    }
}

public static partial class ProfileValidator
{
    private static void ValidateStyle(KeyStyleChange style, string at, ValidationResult result)
    {
        if (style.IsEmpty) result.Errors.Add($"{at} is empty: give background, pattern, frame, badge, badgeColor, motion, effect or mirror.");
        ValidateName<KeyBackgroundStyle>(style.Background, $"{at}.background", result);
        ValidateName<KeyPatternKind>(style.Pattern, $"{at}.pattern", result);
        ValidateName<KeyMotionKind>(style.Motion, $"{at}.motion", result);
        ValidateName<KeyEffectKind>(style.Effect, $"{at}.effect", result);

        if (style.Frame != null && !KeyStyleChange.IsNone(style.Frame) && !ColorRegex().IsMatch(style.Frame))
            result.Errors.Add($"{at}.frame '{style.Frame}' is not a #rrggbb colour (or 'none').");
        if (style.BadgeColor != null && !ColorRegex().IsMatch(style.BadgeColor))
            result.Errors.Add($"{at}.badgeColor '{style.BadgeColor}' is not a #rrggbb colour.");
        if (style.Badge != null && KeyStyleModel.Badge(style.Badge) != style.Badge.Trim())
            result.Errors.Add($"{at}.badge '{style.Badge}' is longer than {KeyStyleModel.MaxBadgeLength} characters.");
    }

    private static void ValidateName<T>(string? value, string at, ValidationResult result) where T : struct, Enum
    {
        if (value != null && !TryName<T>(value, out _))
            result.Errors.Add($"{at} '{value}' is not known ({string.Join(", ", Enum.GetNames<T>())}).");
    }
}
