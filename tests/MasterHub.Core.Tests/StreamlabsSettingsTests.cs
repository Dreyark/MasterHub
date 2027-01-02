using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.Tests;

/// <summary>The Streamlabs connection is stored with the other settings; the token never in plain text.</summary>
public sealed class StreamlabsSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_slobs_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void TheYouTubeKey_IsEncrypted_AndSurvivesOtherCards()
    {
        var first = new ProfileService(_dir, new SecretProtectionService());
        first.SaveYouTubeSettings(new YouTubeSettingsModel { Channel = "@ann", ApiKey = "youtube-api-key" });
        first.SaveObsSettings(first.GetObsSettings());

        Assert.DoesNotContain("youtube-api-key", File.ReadAllText(Path.Combine(_dir, "settings.json")));
        var again = new ProfileService(_dir, new SecretProtectionService()).GetYouTubeSettings();
        Assert.Equal(("@ann", "youtube-api-key"), (again.Channel, again.ApiKey));
    }

    [Fact]
    public void TheSettings_SurviveARestart_WithTheTokenEncrypted()
    {
        var first = new ProfileService(_dir, new SecretProtectionService());
        Assert.Equal(("127.0.0.1", 59650, ""), (first.GetStreamlabsSettings().Host, first.GetStreamlabsSettings().Port, first.GetStreamlabsSettings().ApiToken));

        first.SaveStreamlabsSettings(new StreamlabsSettingsModel { Host = "192.168.1.5", Port = 59651, ApiToken = "token-of-the-other-pc" });
        first.SaveObsSettings(first.GetObsSettings());   // another card saving keeps it

        Assert.DoesNotContain("token-of-the-other-pc", File.ReadAllText(Path.Combine(_dir, "settings.json")));
        var again = new ProfileService(_dir, new SecretProtectionService()).GetStreamlabsSettings();
        Assert.Equal(("192.168.1.5", 59651, "token-of-the-other-pc"), (again.Host, again.Port, again.ApiToken));
    }
}
