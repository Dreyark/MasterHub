using System;
using System.Text.Json.Serialization;

namespace MasterHub.Core.Profiles;

/// <summary>What moves behind the keys (T-23).</summary>
public enum DeckSceneKind
{
    /// <summary>Slow curtains of light.</summary>
    Aurora,
    Rain,
    Snow,
    Fireflies,
    /// <summary>Sparks that rise from a glow at the bottom.</summary>
    Embers,
    Waves,
    Stars
}

/// <summary>The living deck of a page (T-23): a scene that is drawn all the time behind the keys, instead of a wallpaper from a file.</summary>
public sealed class DeckSceneModel
{
    public const int MinPercent = 25;
    public const int MaxPercent = 400;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DeckSceneKind Kind { get; set; }

    /// <summary>The colour of the scene (<c>#rrggbb</c>); empty = the scene's own.</summary>
    public string ColorHex { get; set; } = "";

    /// <summary>How fast it moves, in percent (25–400).</summary>
    public int Speed { get; set; } = 100;

    /// <summary>How much there is of it, in percent (25–400).</summary>
    public int Density { get; set; } = 100;

    /// <summary>A pressed key sends a ring over the deck.</summary>
    public bool Ripples { get; set; } = true;

    /// <summary>The edge light, the faders and the knobs take the colour of the scene while it is shown.</summary>
    public bool LightsFollow { get; set; }

    /// <summary>The busier the processor, the faster the scene moves.</summary>
    public bool FollowsLoad { get; set; }

    /// <summary>While something is played, the scene takes the main colour of its cover. Without a cover it keeps its own colour.</summary>
    public bool FollowsCover { get; set; }

    /// <summary>A percentage from a file or a slider, within the limits.</summary>
    public static int Percent(int value) => Math.Clamp(value, MinPercent, MaxPercent);

    public DeckSceneModel Clone() => (DeckSceneModel)MemberwiseClone();
}
