using System;

namespace MasterHub.Core.Integrations;

/// <summary>Something on a stream that ends by itself: an ad break, or the time until a raid goes.</summary>
/// <param name="Seconds">How long it takes from beginning to end.</param>
public sealed record StreamCountdown(DateTimeOffset EndsAt, int Seconds)
{
    /// <summary>Whole seconds still to go, 0 when it is over. A clock that was set back never shows more than there were.</summary>
    public int SecondsLeft(DateTimeOffset now) => (int)Math.Clamp(Math.Ceiling((EndsAt - now).TotalSeconds), 0, Seconds);

    /// <summary>The countdown while it runs, else <c>null</c>.</summary>
    public StreamCountdown? IfRunning(DateTimeOffset now) => SecondsLeft(now) > 0 ? this : null;
}
