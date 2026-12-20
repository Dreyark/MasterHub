using System.Text.Json;
using System.Text.Json.Nodes;

namespace MasterHub.Core.Profiles;

public partial class ProfileService
{
    private StreamlabsSettingsModel _streamlabsSettings = new();

    public StreamlabsSettingsModel GetStreamlabsSettings() => _streamlabsSettings;

    public void SaveStreamlabsSettings(StreamlabsSettingsModel settings)
    {
        _streamlabsSettings = settings ?? new();
        SaveSettings();
    }

    private void LoadStreamlabsSettings(JsonElement root)
    {
        if (!root.TryGetProperty("StreamlabsSettings", out var section) || section.ValueKind != JsonValueKind.Object) return;

        _streamlabsSettings = JsonSerializer.Deserialize<StreamlabsSettingsModel>(section.GetRawText(), _jsonOptions) ?? new();
        _streamlabsSettings.ApiToken = _secretProtection.Unprotect(_streamlabsSettings.ApiToken) ?? "";
    }

    private JsonNode? StreamlabsSection(JsonObject root) => JsonNode.Parse(JsonSerializer.Serialize(new StreamlabsSettingsModel
    {
        Host = _streamlabsSettings.Host,
        Port = _streamlabsSettings.Port,
        ApiToken = Seal(root, "StreamlabsSettings", "ApiToken", _streamlabsSettings.ApiToken)
    }, _jsonOptions));
}
