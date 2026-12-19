using System;
using System.Collections.Generic;
using System.Globalization;

namespace MasterHub.Core.Diagnostics;

/// <summary>The periodic line about what went to the deck: how much was sent, how much was skipped as unchanged, how long a key takes.</summary>
public static class DeckPerfLine
{
    /// <returns><c>null</c> when nothing was sent in the interval (an idle deck writes nothing).</returns>
    public static string? Format(DeckCounters before, DeckCounters now, TimeSpan interval)
    {
        long keys = now.KeyPictures - before.KeyPictures;
        long dial = now.DialPictures - before.DialPictures;
        long leds = now.LedSent - before.LedSent;
        if (keys <= 0 && dial <= 0 && leds <= 0) return null;

        var inv = CultureInfo.InvariantCulture;
        var parts = new List<string>();
        if (keys > 0)
        {
            double each = (double)Math.Max(0, now.KeyMilliseconds - before.KeyMilliseconds) / keys;
            parts.Add(string.Format(inv, "keys {0} sent ({1:0.#} ms each), {2} unchanged", keys, each, now.KeyPicturesSkipped - before.KeyPicturesSkipped));
        }
        if (dial > 0) parts.Add(string.Format(inv, "dial {0}", dial));
        if (leds > 0) parts.Add(string.Format(inv, "LEDs {0} sent, {1} unchanged", leds, now.LedSkipped - before.LedSkipped));

        return string.Format(inv, "[Deck] last {0} s: {1}", (int)Math.Round(interval.TotalSeconds), string.Join(", ", parts));
    }
}
