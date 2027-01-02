namespace MasterHub.Core.Profiles;

/// <summary>The YouTube channel that is meant when a key names none, and an optional API key (stored encrypted).</summary>
public class YouTubeSettingsModel
{
    public string Channel { get; set; } = "";
    public string ApiKey { get; set; } = "";
}
