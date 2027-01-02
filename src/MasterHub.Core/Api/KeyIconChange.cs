using System;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Packages;
using MasterHub.Core.Rendering;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.Core.Api;

// The icon of a key in an API change (T-21): "lucide:<name>" from the bundled library or "emoji:<character>", never a file.

public static partial class ProfileValidator
{
    private const int SuggestedIcons = 5;

    private static void ValidateIcon(ControlChange c, string at, ValidationResult result)
    {
        if (string.IsNullOrEmpty(c.Icon))
        {
            if (!string.IsNullOrEmpty(c.IconColor)) result.Errors.Add($"{at}.iconColor goes with 'icon'.");
            return;
        }

        if (c.Clear || ParseControl(c.Control) is not { Gesture: KeyGesture.Press })
            result.Errors.Add($"{at}: 'icon' is the picture of a key (keys.N); it cannot go with 'clear'.");
        if (!string.IsNullOrEmpty(c.Image))
            result.Errors.Add($"{at}: 'icon' and 'image' are both the picture of the key; give one of them.");
        ValidateColor(c.IconColor, $"{at}.iconColor", result);

        if (!KeyStyleChange.IsNone(c.Icon) && IconProblem(c.Icon) is { } problem) result.Errors.Add($"{at}.icon '{c.Icon}' {problem}");
    }

    private static string? IconProblem(string text)
    {
        var icon = IconRef.Parse(text);
        if (icon is { Kind: IconRefKind.Emoji } emoji)
            return ButtonImageRenderer.CanDrawEmoji(emoji.Value) ? null : "cannot be drawn: give one single emoji or symbol (no flags, skin tones or joined ones).";

        bool isLucide = text.StartsWith(IconRef.LucidePrefix, StringComparison.OrdinalIgnoreCase);
        if (icon is { Kind: IconRefKind.Lucide } lucide && IconLibrary.Shared.Find(lucide.Value) != null) return null;

        // a bare word is most likely a name without its prefix; a path must not be searched for
        string word = isLucide ? text[IconRef.LucidePrefix.Length..] : text;
        var similar = word.IndexOfAny(new[] { '\\', '/', ':' }) >= 0
            ? Array.Empty<string>()
            : IconLibrary.Shared.Search(word, SuggestedIcons).Select(i => IconRef.LucidePrefix + i.Name).ToArray();
        string hint = similar.Length > 0 ? $" Similar: {string.Join(", ", similar)}." : "";
        return (isLucide ? "is not in the icon library." : "is not an icon: give lucide:<name>, emoji:<character> or 'none'.") + hint;
    }
}

public sealed partial class LocalApiServer
{
    private MediaStore Media => new(_options.BaseDirectory);

    /// <summary>Draws the (validated) icon of a change into the media store, where the Studio keeps the icons it puts on keys.</summary>
    /// <param name="profile">Where the key is: without a colour of its own the icon takes the colour of the key's text.</param>
    private void DrawIcon(ControlChange change, ProfileModel? profile)
    {
        if (string.IsNullOrEmpty(change.Icon)) return;
        if (KeyStyleChange.IsNone(change.Icon))
        {
            change.ImagePath = "";
            return;
        }

        int page = change.Page ?? 1;
        var keys = profile?.Pages is { } pages && page <= pages.Count ? pages[page - 1].Keys : profile?.Keys;
        int? index = ProfileValidator.ParseKeyIndex(change.Control);
        string? colour = new[] { change.IconColor, change.TextColorHex, keys?.FirstOrDefault(k => k.Index == index)?.TextColorHex }
            .FirstOrDefault(c => !string.IsNullOrEmpty(c));

        change.ImagePath = IconFiles.Save(IconRef.Parse(change.Icon)!.Value, IconLibrary.Shared, Media, colour ?? "#ffffff");
    }
}
