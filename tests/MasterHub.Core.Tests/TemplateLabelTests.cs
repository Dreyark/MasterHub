using System.Text.Json;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles.Templates;

namespace MasterHub.Tests;

/// <summary>T-34 #15: the words of the ready-made profiles are in every language (names and short marks stay as they are).</summary>
public sealed class TemplateLabelTests
{
    private static readonly HashSet<string> SameEverywhere = new()
    {
        "1", "2", "3", "4", "5", "6", "7", "8", "Q", "CPU", "RAM", "GPU", "FPS", "TAB", "GIT", "NET", "PTT", "VCAM"
    };

    private static string Root()
    {
        string? root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "MasterHub.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        return root!;
    }

    private static Dictionary<string, string> Locale(string language) => JsonSerializer.Deserialize<Dictionary<string, string>>(
        File.ReadAllText(Path.Combine(Root(), "src", "MasterHub.Core", "Localization", "Locales", language + ".json")))!;

    private static IEnumerable<string> Titles() =>
        Directory.GetFiles(Path.Combine(Root(), "src", "MasterHub.Core", "Profiles", "Templates"), "*.json")
            .SelectMany(file => JsonDocument.Parse(File.ReadAllText(file)).RootElement.GetProperty("keys").EnumerateArray()
                .Select(k => k.TryGetProperty("title", out var t) ? t.GetString() ?? "" : ""))
            .Where(t => t.Length > 0)
            .Distinct();

    private static string Key(string title) => "TplLabel_" + title.Replace(" -", "_minus").Replace(" +", "_plus").Replace(' ', '_');

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    public void EveryWordOfATemplate_IsInTheLanguage_AndFitsAKey(string language)
    {
        var words = Locale(language);

        var missing = Titles().Where(t => !SameEverywhere.Contains(t) && !words.ContainsKey(Key(t))).ToList();
        var long_ = words.Where(w => w.Key.StartsWith("TplLabel_") && w.Value.Length > 14).Select(w => w.Value).ToList();

        Assert.Empty(missing);
        Assert.Empty(long_);
    }

    [Fact]
    public void AWordWithoutATranslation_StaysAsItIs()
    {
        Assert.Equal("Q", ProfileTemplateService.Label("Q"));
        Assert.Equal("", ProfileTemplateService.Label(""));
        Assert.Equal(LocalizationService.Instance.GetString("TplLabel_VOL_minus", "?"), ProfileTemplateService.Label("VOL -"));
    }
}
