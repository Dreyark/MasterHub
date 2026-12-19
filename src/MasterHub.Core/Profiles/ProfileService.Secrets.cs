using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using MasterHub.Core.Security;

namespace MasterHub.Core.Profiles;

public partial class ProfileService
{
    private static readonly string[] _profileSecrets =
        { "ObsPassword", "TwitchOAuthToken", "YouTubeApiKey", "StreamlabsApiToken", "DiscordAccessToken" };

    /// <summary>The value of a settings.json secret as it is written back (see <see cref="SecretFields.Seal"/>).</summary>
    private string Seal(JsonObject root, string section, string field, string? plain)
        => SecretFields.Seal(_secretProtection, plain, (root[section] as JsonObject)?[field]?.GetValue<string>()) ?? "";

    private void SealProfileSecrets(JsonObject node, string path)
    {
        JsonObject? stored = null;
        bool read = false;
        foreach (var field in _profileSecrets)
        {
            if (node[field] is not { } value) continue;
            string? plain = value.GetValue<string>();
            // the file is only read for an empty field: that is the one case where what it holds matters
            if (string.IsNullOrEmpty(plain) && !read)
            {
                read = true;
                stored = ReadStoredProfile(path);
            }
            node[field] = SecretFields.Seal(_secretProtection, plain, stored?[field]?.GetValue<string>());
        }
    }

    private static JsonObject? ReadStoredProfile(string path)
    {
        try
        {
            return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject : null;
        }
        catch (System.Exception ex) when (ex is IOException or JsonException or System.UnauthorizedAccessException)
        {
            return null;
        }
    }
}
