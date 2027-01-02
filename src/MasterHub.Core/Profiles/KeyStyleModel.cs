using System.Globalization;
using System.Text.Json.Serialization;

namespace MasterHub.Core.Profiles;

/// <summary>How the colour of a key is laid on it.</summary>
public enum KeyBackgroundStyle
{
    Flat,
    Gradient,
    Glass,
    /// <summary>A black key with a ring in its colour.</summary>
    Outline
}

/// <summary>A quiet pattern over the key's colour, under its picture and text.</summary>
public enum KeyPatternKind
{
    None,
    Dots,
    Stripes,
    Grid,
    Checks
}

/// <summary>A slow movement of the whole key.</summary>
public enum KeyMotionKind
{
    None,
    /// <summary>Dims and brightens.</summary>
    Pulse,
    /// <summary>A band of light runs across, then rests.</summary>
    Shine,
    /// <summary>A soft ring at the edge comes and goes.</summary>
    Glow
}

/// <summary>An effect on the whole key: its background, picture and text. Still; <see cref="KeyMotionKind"/> can run on top.</summary>
public enum KeyEffectKind
{
    None,
    /// <summary>An old film: faded warm colours, grain, scratches and dark corners.</summary>
    Film,
    /// <summary>A disturbed picture: shifted strips, split colours and scan lines.</summary>
    Glitch,
    /// <summary>A glowing tube around the key and light around its text.</summary>
    Neon
}

/// <summary>The extras of a key's look (T-21 c/e). A key without any has no <c>Style</c> at all in its profile.</summary>
public sealed class KeyStyleModel
{
    /// <summary>What still reads on a 72 px key.</summary>
    public const int MaxBadgeLength = 3;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyBackgroundStyle Background { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyPatternKind Pattern { get; set; }

    /// <summary>A ring around the key; empty = none of its own.</summary>
    public string FrameColorHex { get; set; } = "";

    /// <summary>A short text in the top right corner.</summary>
    public string BadgeText { get; set; } = "";

    public string BadgeColorHex { get; set; } = "";

    /// <summary>The picture is shown left-to-right reversed (an arrow that should point the other way).</summary>
    public bool MirrorPicture { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyMotionKind Motion { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyEffectKind Effect { get; set; }

    [JsonIgnore]
    public bool IsDefault => Background == KeyBackgroundStyle.Flat && Pattern == KeyPatternKind.None && string.IsNullOrWhiteSpace(FrameColorHex) &&
                             string.IsNullOrWhiteSpace(BadgeText) && !MirrorPicture && Motion == KeyMotionKind.None && Effect == KeyEffectKind.None;

    [JsonIgnore]
    internal string CacheKey => $"{Background}|{Pattern}|{FrameColorHex}|{Badge(BadgeText)}|{BadgeColorHex}|{MirrorPicture}|{Effect}";

    /// <summary>The badge as it is drawn: trimmed, at most <see cref="MaxBadgeLength"/> characters (an emoji is one).</summary>
    public static string Badge(string? text)
    {
        string trimmed = text?.Trim() ?? "";
        var info = new StringInfo(trimmed);
        return info.LengthInTextElements <= MaxBadgeLength ? trimmed : info.SubstringByTextElements(0, MaxBadgeLength);
    }

    public KeyStyleModel Clone() => (KeyStyleModel)MemberwiseClone();
}
