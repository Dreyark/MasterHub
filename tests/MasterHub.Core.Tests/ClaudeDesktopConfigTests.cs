using System;
using System.IO;
using System.Text.Json.Nodes;
using MasterHub.Core.Api.Client;
using Xunit;

namespace MasterHub.Core.Tests;

public sealed class ClaudeDesktopConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_claude_" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "claude_desktop_config.json");
    private const string Cli = @"C:\Program Files\MasterHub\masterhub-cli.exe";

    public ClaudeDesktopConfigTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Connect_KeepsEverythingElse_AndCopiesTheFileAside()
    {
        const string before = """{"theme":"dark","mcpServers":{"other":{"command":"x"}}}""";
        File.WriteAllText(File_, before);

        Assert.Equal(ClaudeConnectResult.Added, ClaudeDesktopConfig.Connect(_dir, Cli));

        var root = JsonNode.Parse(File.ReadAllText(File_))!;
        Assert.Equal("dark", root["theme"]!.GetValue<string>());
        Assert.Equal("x", root["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Equal(Cli, root["mcpServers"]!["masterhub"]!["command"]!.GetValue<string>());
        Assert.Equal("--mcp", root["mcpServers"]!["masterhub"]!["args"]![0]!.GetValue<string>());
        Assert.Equal(before, File.ReadAllText(File_ + ClaudeDesktopConfig.BackupSuffix));

        Assert.Equal(ClaudeConnectResult.AlreadyThere, ClaudeDesktopConfig.Connect(_dir, Cli));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"mcpServers":5}""")]
    public void AFileThatIsNotUnderstood_IsNeverOverwritten(string content)
    {
        File.WriteAllText(File_, content);

        Assert.Equal(ClaudeConnectResult.InvalidJson, ClaudeDesktopConfig.Connect(_dir, Cli));
        Assert.Equal(content, File.ReadAllText(File_));
    }

    [Fact]
    public void WithoutAFile_OneIsMade_AndWithoutTheFolderNothingIs()
    {
        Assert.Equal(ClaudeConnectResult.Added, ClaudeDesktopConfig.Connect(_dir, Cli));
        Assert.False(File.Exists(File_ + ClaudeDesktopConfig.BackupSuffix));
        Assert.Equal(ClaudeConnectResult.NotInstalled, ClaudeDesktopConfig.Connect(Path.Combine(_dir, "nope"), Cli));
    }

    [Fact]
    public void BothKindsOfInstall_AreFound()
    {
        string roaming = Path.Combine(_dir, "roaming"), local = Path.Combine(_dir, "local");
        string store = Path.Combine(local, "Packages", "Claude_abc", "LocalCache", "Roaming", "Claude");
        Directory.CreateDirectory(store);
        Directory.CreateDirectory(Path.Combine(roaming, "Claude"));

        Assert.Equal(new[] { store, Path.Combine(roaming, "Claude") }, ClaudeDesktopConfig.Folders(roaming, local));
    }
}
