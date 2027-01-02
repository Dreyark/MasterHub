using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MasterHub.Core.Integrations.Discord;

public sealed partial class DiscordService
{
    private const int VoiceChannel = 2, StageChannel = 13;

    public async Task<IReadOnlyList<DiscordVoiceChannel>?> GetVoiceChannelsAsync(CancellationToken cancellationToken = default)
    {
        var guilds = await SendRpcCommandAsync("GET_GUILDS", new { }, null, cancellationToken).ConfigureAwait(false);
        if (List(guilds, "guilds") is not { } servers) return null;

        var found = new List<DiscordVoiceChannel>();
        foreach (var server in servers.EnumerateArray())
        {
            if (Word(server, "id") is not { } id) continue;

            var channels = await SendRpcCommandAsync("GET_CHANNELS", new { guild_id = id }, null, cancellationToken).ConfigureAwait(false);
            if (List(channels, "channels") is not { } list) continue;
            foreach (var channel in list.EnumerateArray())
                if (channel.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.Number && type.GetInt32() is VoiceChannel or StageChannel &&
                    Word(channel, "id") is { } channelId)
                    found.Add(new DiscordVoiceChannel(channelId, Word(channel, "name") ?? channelId, Word(server, "name") ?? ""));
        }
        return found;
    }

    private static JsonElement? List(JsonElement? data, string name) =>
        data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array ? list : null;
}
