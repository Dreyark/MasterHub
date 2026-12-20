namespace MasterHub.Core.Profiles;

public class TwitchSettingsModel
{
    public string Channel { get; set; } = "";
    public string BotUsername { get; set; } = "";
    public string OAuthToken { get; set; } = "";

    /// <summary>Renews <see cref="OAuthToken"/> after a sign-in with a code; empty for a token pasted by hand. Stored encrypted.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RefreshToken { get; set; }
    public string ClientId { get; set; } = "";
    public bool AutoConnect { get; set; } = true;
}
