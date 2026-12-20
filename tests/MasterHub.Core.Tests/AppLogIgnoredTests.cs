using MasterHub.Core.Diagnostics;

namespace MasterHub.Tests;

/// <summary>Errors the app carries on from leave one line per place (ROADMAP B-04).</summary>
public sealed class AppLogIgnoredTests
{
    [Fact]
    public void APlace_IsNotedOnce_WithoutTheMessage_AndCancellingNever()
    {
        var lines = new List<string>();
        void Listen(DateTime at, string text) { if (text.Contains(nameof(AppLogIgnoredTests))) lines.Add(text); }
        AppLog.Written += Listen;
        try
        {
            for (int i = 0; i < 3; i++) AppLog.Ignored(new IOException("C:\\Users\\someone\\secret.txt"));
            AppLog.Ignored(new OperationCanceledException());
        }
        finally { AppLog.Written -= Listen; }

        string line = Assert.Single(lines);
        Assert.StartsWith($"[Ignored] IOException in {nameof(AppLogIgnoredTests)}.", line);
        Assert.DoesNotContain("secret", line);
    }

    [Fact]
    public void NoEmptyCatch_IsLeftInTheSources()
    {
        string? root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "MasterHub.slnx"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);

        // a block with a comment that says why nothing has to be done is allowed
        var empty = new System.Text.RegularExpressions.Regex(@"catch(\s*\(\s*(System\.)?Exception\s*\))?\s*\{\s*\}");
        var found = Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && empty.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName);

        Assert.Empty(found);
    }
}
