using System.Text.Json;
using System.Text.RegularExpressions;

namespace MasterHub.Tests;

/// <summary>Every message an integration asks for has a text in all six languages, with the same placeholders.</summary>
public sealed class ServiceTextTests
{
    [Fact]
    public void EveryMessage_IsInEveryLanguage_WithTheSamePlaceholders()
    {
        string? root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "MasterHub.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);

        // the name may be the first argument or one of the two sides of a condition
        var names = Directory.GetFiles(Path.Combine(root, "src", "MasterHub.Core", "Integrations"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "ServiceText\\.Of\\((?:\\w+ \\? )?\"(\\w+)\"(?: : \"(\\w+)\")?"))
            .SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value })
            .Where(n => n.Length > 0).Select(n => "Msg_" + n).Distinct().ToList();
        Assert.True(names.Count > 60);

        Dictionary<string, string> Load(string language) => JsonSerializer.Deserialize<Dictionary<string, string>>(
            File.ReadAllText(Path.Combine(root!, "src", "MasterHub.Core", "Localization", "Locales", language + ".json")))!;
        static string Placeholders(string text) => string.Join("", Regex.Matches(text, "\\{\\d+").Select(m => m.Value).Distinct().Order());

        var english = Load("en");
        foreach (var language in new[] { "pl", "en", "de", "es", "fr", "ja" })
        {
            var texts = Load(language);
            Assert.DoesNotContain(names, n => !texts.ContainsKey(n));
            Assert.DoesNotContain(names, n => Placeholders(texts[n]) != Placeholders(english[n]));
        }
    }
}
