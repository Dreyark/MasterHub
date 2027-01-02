using System.Text.Json;
using System.Text.RegularExpressions;

namespace MasterHub.Core.Tests;

/// <summary>
/// The app has six languages, so a Polish text in the code is one that five of them show wrongly. It belongs into the locale files;
/// log lines are English, because they end up in the diagnostics report.
/// </summary>
public class PolishTextTests
{
    /// <summary>Polish words that are compared, not shown: file name, then a part of the line.</summary>
    private static readonly (string File, string Part, string Why)[] Allowed =
    {
        ("CanvasViewModel.cs", "ctiveFilter", "ids of the filter, the buttons have their own texts"),
        ("SliderItemViewModel.cs", "target.Contains(", "names saved by older versions"),
        ("StatusMessageTone.cs", "ErrorWords", "words of an error message"),
        ("TeamsService.cs", "title.Contains(", "title of the Teams window in Polish"),
        ("LocalizationService.cs", "Polski (PL)", "a language is named in its own language"),
    };

    private static readonly Regex Literal = new(@"""(?:[^""\\\r\n]|\\.)*""", RegexOptions.Compiled);
    private static readonly Regex Letters = new("[ąćęłńśźżĄĆĘŁŃŚŹŻ]", RegexOptions.Compiled);
    private static readonly Regex Word = new(@"[^\W\d_]{3,}", RegexOptions.Compiled);

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MasterHub.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>Words of the Polish locale that no other European locale uses: they catch Polish without Polish letters ("Nowy folder").</summary>
    private static HashSet<string> PolishWords(string root)
    {
        HashSet<string> Words(string language) => JsonSerializer
            .Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(root, "src", "MasterHub.Core", "Localization", "Locales", language + ".json")))!
            .Values.SelectMany(v => Word.Matches(v).Select(m => m.Value.ToLowerInvariant())).ToHashSet();

        var polish = Words("pl");
        foreach (var other in new[] { "en", "de", "fr", "es" }) polish.ExceptWith(Words(other));
        polish.ExceptWith(new[] { "www", "internet" });
        return polish;
    }

    private static IEnumerable<string> Find(string code, HashSet<string> polishWords)
    {
        code = Regex.Replace(code, @"(?m)^\s*//.*$", "");
        code = Regex.Replace(code, @"(?m)(?<![:""])//(?!/)[^""\r\n]*$", "");
        // the second text of GetString("Key", "…") is only a fallback
        code = Regex.Replace(code, @"(""[A-Za-z0-9_.]+"",\s*)\$?""(?:[^""\\\r\n]|\\.)*""", "$1\"\"");
        foreach (var line in code.Split('\n'))
        {
            bool polish = Literal.Matches(line).Any(m => Letters.IsMatch(m.Value) ||
                Word.Matches(Regex.Replace(m.Value, @"\{[^}]*\}", " ")).Any(w => polishWords.Contains(w.Value.ToLowerInvariant())));
            if (polish) yield return line.Trim();
        }
    }

    [Fact]
    public void NoPolishText_OutsideTheLocales()
    {
        string root = Root();
        var words = PolishWords(root);
        var found = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string path = file.Replace('\\', '/');
            if (path.Contains("/obj/") || path.Contains("/bin/")) continue;
            string name = Path.GetFileName(file);
            found.AddRange(Find(File.ReadAllText(file), words)
                .Where(line => !Allowed.Any(a => a.File == name && line.Contains(a.Part)))
                .Select(line => name + ": " + line));
        }
        Assert.True(found.Count == 0, "Polish text outside the locale files:\n" + string.Join("\n", found.Take(20)));
    }

    [Theory]
    [InlineData("Title = \"Błąd zapisu\";", true)]
    [InlineData("Name = \"Nowy folder\";", true)]                      // no Polish letters
    [InlineData("Log($\"Wykryto {count}\");", true)]
    [InlineData("Title = GetString(\"Nav_Folder\", \"Nowy folder\");", false)]
    [InlineData("// Nowy \"folder\"", false)]
    [InlineData("Name = \"New folder\";", false)]
    public void TheCheck_KnowsPolishFromEnglish(string code, bool polish) => Assert.Equal(polish, Find(code, PolishWords(Root())).Any());
}
