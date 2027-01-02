using System.Text.Json.Serialization;

namespace MasterHub.Core.Profiles;

/// <summary>
/// The look a profile gives to keys that are new (T-21 f): colours, background style, pattern, effect, frame and fonts. No picture, badge or
/// animation: those belong to one key.
/// </summary>
public sealed class NewKeyLookModel
{
    public string BackgroundColorHex { get; set; } = "#000000";
    public string TextColorHex { get; set; } = "#FFFFFF";
    public string SubtitleColorHex { get; set; } = "#A1A1AA";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyBackgroundStyle Background { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyPatternKind Pattern { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public KeyEffectKind Effect { get; set; }

    public string FrameColorHex { get; set; } = "";

    public string TitleFontFamily { get; set; } = "";
    public int TitleFontSize { get; set; }
    public bool TitleIsBold { get; set; } = true;
    public bool TitleIsItalic { get; set; }

    public string SubtitleFontFamily { get; set; } = "";
    public int SubtitleFontSize { get; set; }
    public bool SubtitleIsBold { get; set; }
    public bool SubtitleIsItalic { get; set; }
}
