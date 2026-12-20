using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Templates;
using MasterHub.Core.SystemControl;

namespace MasterHub.Tests;

/// <summary>The shortcut packs for programs (T-10): every shortcut can be sent, and each pack says where it was read.</summary>
public sealed class ShortcutPackTests
{
    private static readonly string[] Packs = { "web-browser", "vs-code", "windows-explorer", "zoom-meetings", "gimp", "kdenlive", "audacity" };

    [Fact]
    public void EveryPack_IsValid_AndNamesItsSources()
    {
        var all = ProfileTemplateService.LoadEmbedded();
        foreach (string id in Packs)
        {
            var pack = all.Single(t => t.Id == id);

            Assert.Empty(ProfileTemplateService.Validate(pack));
            Assert.NotEmpty(pack.Sources);
            Assert.All(pack.Sources, s => Assert.StartsWith("https://", s));
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", pack.Checked);
            Assert.All(pack.Keys, k => Assert.NotEqual(0, HotkeyParser.Parse(k.Parameter)!.MainKey));
        }
    }

    [Theory]
    [InlineData("Ctrl+`", 0xC0)]
    [InlineData("Ctrl+/", 0xBF)]
    [InlineData("Ctrl+Plus", 0xBB)]
    [InlineData("Ctrl+-", 0xBD)]
    [InlineData("[", 0xDB)]
    [InlineData("Ctrl+\\", 0xDC)]
    public void ThePunctuationKeys_AreRead(string text, int key) => Assert.Equal(key, HotkeyParser.Parse(text)!.MainKey);
}
