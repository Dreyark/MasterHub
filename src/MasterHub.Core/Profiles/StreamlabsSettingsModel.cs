namespace MasterHub.Core.Profiles;

/// <summary>Where Streamlabs Desktop is. The token is only needed for another computer; it is stored encrypted.</summary>
public class StreamlabsSettingsModel
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 59650;
    public string ApiToken { get; set; } = "";
}
