using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.HomeAssistant;

/// <summary>Where a device stands now.</summary>
/// <param name="Percent">Within its range, for a ring or a bar.</param>
/// <param name="Value">In the unit of the device, e.g. 21.5 degrees.</param>
/// <param name="HasOwnUnit">The value says more than the percentage: a thermostat, a number.</param>
public readonly record struct HomeAssistantLevel(int Percent, double Value, bool HasOwnUnit);

/// <summary>
/// Sets whatever a device of Home Assistant has a level of: the brightness of a light, a volume, the position of a blind, the speed of a fan,
/// the temperature of a thermostat, a number. A fader gives a percentage of the range, a knob steps from where the device stands.
/// </summary>
public sealed class HomeAssistantLevels(IHomeAssistantService home, Func<DateTimeOffset>? now = null)
{
    private readonly record struct Range(double Min, double Max, double Step, double Detent);

    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.UtcNow);

    /// <summary>What was asked for a moment ago. A blind on its way, or a speaker that answers late, still reports the old level.</summary>
    private readonly ConcurrentDictionary<string, (double Value, DateTimeOffset Until)> _asked = new(StringComparer.OrdinalIgnoreCase);

    private static string DomainOf(string entityId) => entityId.IndexOf('.') is > 0 and var dot && dot < entityId.Length - 1 ? entityId[..dot].ToLowerInvariant() : "";

    /// <summary>True for the id of a kind of device that has a level, e.g. <c>light.desk</c> or <c>cover.blind</c>.</summary>
    public static bool Supports(string? entityId) =>
        DomainOf((entityId ?? "").Trim()) is "light" or "media_player" or "cover" or "fan" or "climate" or "number" or "input_number";

    /// <summary>The kinds of <see cref="Supports"/>, for a message.</summary>
    public const string Kinds = "light, media_player, cover, fan, climate, number or input_number";

    /// <summary>The device a control names; empty for the list of modes that older profiles may still have in the same field.</summary>
    public static string EntityOf(string? parameter) => parameter == null || parameter.Contains(',') ? "" : parameter.Trim();

    /// <summary>How long to wait between two commands while a control moves: a motor or a heating must not be sent every step on the way.</summary>
    public static TimeSpan RestOf(string entityId) =>
        DomainOf(entityId) is "cover" or "climate" ? TimeSpan.FromSeconds(1) : TimeSpan.FromMilliseconds(100);

    /// <summary>The light a control without a name stands for: the first by its id.</summary>
    public string FirstLight() =>
        home.Entities.Select(e => e.EntityId).Where(id => DomainOf(id) == "light").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? "";

    /// <summary>Goes to a percentage of the range. <c>null</c> when that did not work.</summary>
    public async Task<HomeAssistantLevel?> SetAsync(string entityId, double percent, CancellationToken ct = default)
    {
        if (!Supports(entityId) || !home.IsConnected) return null;
        var entity = await home.GetEntityStateAsync(entityId, ct).ConfigureAwait(false);
        if (RangeOf(entityId, entity) is not { } range) return null;

        return await SendAsync(entityId, range.Min + Math.Clamp(percent, 0, 100) / 100 * (range.Max - range.Min), range, ct).ConfigureAwait(false);
    }

    /// <summary>Goes some detents of a knob up or down. <c>null</c> when that did not work or the device does not say where it stands.</summary>
    public async Task<HomeAssistantLevel?> StepAsync(string entityId, int detents, CancellationToken ct = default)
    {
        if (!Supports(entityId) || !home.IsConnected) return null;
        if (await home.GetEntityStateAsync(entityId, ct).ConfigureAwait(false) is not { } entity || RangeOf(entityId, entity) is not { } range) return null;

        double? standing = _asked.TryGetValue(entityId, out var asked) && _now() < asked.Until ? asked.Value : LevelOf(entity);
        if (standing is not { } from) return null;

        double to = Math.Clamp(from + detents * range.Detent, range.Min, range.Max);
        return to == from ? Result(entityId, from, range) : await SendAsync(entityId, to, range, ct).ConfigureAwait(false);
    }

    private async Task<HomeAssistantLevel?> SendAsync(string entityId, double value, Range range, CancellationToken ct)
    {
        value = Math.Clamp(Math.Round(range.Min + Math.Round((value - range.Min) / range.Step) * range.Step, 4), range.Min, range.Max);
        string domain = DomainOf(entityId);
        bool sent = domain switch
        {
            "light" when value <= 0 => await home.TurnOffAsync(entityId, ct).ConfigureAwait(false),
            "light" => await home.SetLightBrightnessAsync(entityId, (int)value, ct).ConfigureAwait(false),
            "media_player" => await CallAsync("volume_set", "volume_level", value),
            "cover" => await CallAsync("set_cover_position", "position", (int)value),
            "fan" => await CallAsync("set_percentage", "percentage", (int)value),
            "climate" => await CallAsync("set_temperature", "temperature", value),
            _ => await CallAsync("set_value", "value", value)
        };
        if (!sent) return null;

        _asked[entityId] = (value, _now().AddSeconds(domain == "cover" ? 20 : 3));
        return Result(entityId, value, range);

        Task<bool> CallAsync(string service, string field, object to) =>
            home.CallServiceAsync(domain, service, entityId, new Dictionary<string, object> { ["entity_id"] = entityId, [field] = to }, ct);
    }

    private static HomeAssistantLevel Result(string entityId, double value, Range range) =>
        new((int)Math.Round((value - range.Min) / (range.Max - range.Min) * 100), value, DomainOf(entityId) is "climate" or "number" or "input_number");

    /// <summary><c>null</c> for a device that is unavailable, or a number whose limits are not known.</summary>
    private static Range? RangeOf(string entityId, HomeAssistantEntityModel? entity)
    {
        if (string.Equals(entity?.State, "unavailable", StringComparison.OrdinalIgnoreCase)) return null;

        switch (DomainOf(entityId))
        {
            case "light": return new Range(0, 255, 1, 15);
            case "media_player": return new Range(0, 1, 0.01, 0.02);
            case "cover": return new Range(0, 100, 1, 5);
            case "fan": return new Range(0, 100, 1, Math.Max(5, entity?.Attributes.Number("percentage_step") ?? 0));
        }

        bool climate = DomainOf(entityId) == "climate";
        if (entity?.Attributes is not { } a || a.Number(climate ? "min_temp" : "min") is not { } min || a.Number(climate ? "max_temp" : "max") is not { } max || max <= min) return null;

        double step = a.Number(climate ? "target_temp_step" : "step") is { } own and > 0 ? own : climate ? 0.5 : 1;
        // 0 … 1000 by ones would take for ever: a detent is at least a fiftieth of the range, in whole steps
        return new Range(min, max, step, climate ? step : Math.Max(1, Math.Round((max - min) / 50 / step)) * step);
    }

    private static double? LevelOf(HomeAssistantEntityModel entity) => DomainOf(entity.EntityId) switch
    {
        "light" => entity.IsOn ? entity.Brightness ?? 255 : 0,   // the brightness of a light that is off is the one it had
        "media_player" => entity.Attributes.Number("volume_level"),
        "cover" => entity.Attributes.Number("current_position") ?? entity.Attributes.Number("current_cover_position"),
        "fan" => entity.IsOn ? entity.Attributes.Number("percentage") : 0,
        "climate" => entity.Attributes.Number("temperature"),
        _ => double.TryParse(entity.State, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : null
    };
}
