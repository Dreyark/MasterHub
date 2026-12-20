using System.Text.RegularExpressions;
namespace MasterHub.Tests;

/// <summary>Every word the renderer asks for has a text in all six languages.</summary>
public sealed class KeyWordTests
{
    [Fact]
    public void EveryWord_IsInEveryLanguage()
    {
        string? root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "MasterHub.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);

        var words = Directory.GetFiles(Path.Combine(root, "src", "MasterHub.Core", "Rendering"), "*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "Word\\(\"(\\w+)\"\\)").Select(m => "KeyWord_" + m.Groups[1].Value))
            .Distinct().ToList();
        Assert.True(words.Count > 50);

        foreach (var language in new[] { "pl", "en", "de", "es", "fr", "ja" })
        {
            string file = File.ReadAllText(Path.Combine(root, "src", "MasterHub.Core", "Localization", "Locales", language + ".json"));
            Assert.DoesNotContain(words, w => !file.Contains($"\"{w}\""));
        }
    }
}
