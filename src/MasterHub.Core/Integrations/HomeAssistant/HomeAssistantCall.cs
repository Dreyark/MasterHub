using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MasterHub.Core.Integrations.HomeAssistant;

/// <summary>What a "call service" key says: <c>light.turn_on</c>, then optionally the device and settings, e.g. <c>light.turn_on light.desk {"brightness_pct": 40}</c>.</summary>
public sealed partial record HomeAssistantCall(string Domain, string Service, Dictionary<string, JsonElement> Data)
{
    [GeneratedRegex(@"^(\w+)\.(\w+)$")]
    private static partial Regex ServiceName();

    [GeneratedRegex(@"^\w+\.\w+(,\w+\.\w+)*$")]
    private static partial Regex EntityIds();

    /// <summary><c>null</c> when the text does not have this form.</summary>
    public static HomeAssistantCall? Parse(string? text)
    {
        text = (text ?? "").Trim();
        int brace = text.IndexOf('{');
        var words = (brace < 0 ? text : text[..brace]).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 2 || ServiceName().Match(words[0]) is not { Success: true } service) return null;
        if (words.Length == 2 && !EntityIds().IsMatch(words[1])) return null;

        var data = new Dictionary<string, JsonElement>();
        if (brace >= 0)
        {
            try { data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text[brace..]) ?? data; }
            catch (JsonException) { return null; }
        }
        if (words.Length == 2) data["entity_id"] = JsonSerializer.SerializeToElement(words[1]);
        return new HomeAssistantCall(service.Groups[1].Value, service.Groups[2].Value, data);
    }
}
