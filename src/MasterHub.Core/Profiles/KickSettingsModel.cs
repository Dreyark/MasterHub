namespace MasterHub.Core.Profiles;

public class KickSettingsModel
{
    public string Channel { get; set; } = "";
    public string BotUsername { get; set; } = "";
    public string AuthToken { get; set; } = "";

    /// <summary>The user's own Kick app (kick.com/settings/developer), for signing in; the secret is stored encrypted.</summary>
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    /// <summary>Renews <see cref="AuthToken"/> after a sign-in; empty for a token pasted by hand. Stored encrypted.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? RefreshToken { get; set; }
    public bool AutoConnect { get; set; } = true;
}
