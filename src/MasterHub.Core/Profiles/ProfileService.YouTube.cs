using System.Text.Json;
using System.Text.Json.Nodes;

namespace MasterHub.Core.Profiles;

public partial class ProfileService
{
    private YouTubeSettingsModel _youTubeSettings = new();

    public YouTubeSettingsModel GetYouTubeSettings() => _youTubeSettings;

    public void SaveYouTubeSettings(YouTubeSettingsModel settings)
    {
        _youTubeSettings = settings ?? new();
        SaveSettings();
    }

    private void LoadYouTubeSettings(JsonElement root)
    {
        if (!root.TryGetProperty("YouTubeSettings", out var section) || section.ValueKind != JsonValueKind.Object) return;

        _youTubeSettings = JsonSerializer.Deserialize<YouTubeSettingsModel>(section.GetRawText(), _jsonOptions) ?? new();
        _youTubeSettings.ApiKey = _secretProtection.Unprotect(_youTubeSettings.ApiKey) ?? "";
    }

    private JsonNode? YouTubeSection(JsonObject root) => JsonNode.Parse(JsonSerializer.Serialize(new YouTubeSettingsModel
    {
        Channel = _youTubeSettings.Channel,
        ApiKey = Seal(root, "YouTubeSettings", "ApiKey", _youTubeSettings.ApiKey)
    }, _jsonOptions));
}
