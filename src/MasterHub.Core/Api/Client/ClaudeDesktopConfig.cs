using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MasterHub.Core.Api.Client;

public enum ClaudeConnectResult
{
    Added,
    AlreadyThere,
    /// <summary>No Claude Desktop data folder on this PC.</summary>
    NotInstalled,
    /// <summary>The file is not JSON: it is never overwritten.</summary>
    InvalidJson,
    WriteFailed,
}

/// <summary>
/// Adds the MCP server (T-26) to Claude Desktop's <c>claude_desktop_config.json</c>. Only the <c>masterhub</c> entry is
/// touched, everything else stays, and the file is copied aside before it is changed.
/// </summary>
public static class ClaudeDesktopConfig
{
    public const string ServerName = "masterhub";
    public const string BackupSuffix = ".masterhub-backup";

    /// <summary>The folders a Claude Desktop keeps its configuration in: the installer's and the Microsoft Store's.</summary>
    public static IReadOnlyList<string> Folders(string? roaming = null, string? local = null)
    {
        roaming ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        local ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var found = new List<string>();
        string packages = Path.Combine(local, "Packages");
        if (Directory.Exists(packages))
        {
            foreach (var package in Directory.GetDirectories(packages, "Claude_*"))
            {
                string folder = Path.Combine(package, "LocalCache", "Roaming", "Claude");
                if (Directory.Exists(folder)) found.Add(folder);
            }
        }

        string classic = Path.Combine(roaming, "Claude");
        if (Directory.Exists(classic)) found.Add(classic);
        return found;
    }

    /// <summary>The command for Claude Code (it keeps its configuration itself).</summary>
    public static string CodeCommand(string cliPath) => $"claude mcp add {ServerName} -- \"{cliPath}\" --mcp";

    public static ClaudeConnectResult Connect(string folder, string cliPath)
    {
        if (!Directory.Exists(folder)) return ClaudeConnectResult.NotInstalled;
        string file = Path.Combine(folder, "claude_desktop_config.json");

        try
        {
            string text = File.Exists(file) ? File.ReadAllText(file) : "";
            JsonObject root;
            if (string.IsNullOrWhiteSpace(text)) root = new JsonObject();
            else if (JsonNode.Parse(text) is JsonObject parsed) root = parsed;
            else return ClaudeConnectResult.InvalidJson;

            if (root["mcpServers"] is not null and not JsonObject) return ClaudeConnectResult.InvalidJson;
            var servers = root["mcpServers"] as JsonObject;
            if (servers == null) root["mcpServers"] = servers = new JsonObject();

            if (servers[ServerName] is JsonObject known && known["command"] is JsonValue command &&
                command.TryGetValue<string>(out var path) && string.Equals(path, cliPath, StringComparison.OrdinalIgnoreCase))
                return ClaudeConnectResult.AlreadyThere;

            servers[ServerName] = new JsonObject { ["command"] = cliPath, ["args"] = new JsonArray("--mcp") };

            if (text.Length > 0) File.Copy(file, file + BackupSuffix, overwrite: true);
            File.WriteAllText(file + ".tmp", root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(file + ".tmp", file, overwrite: true);
            return ClaudeConnectResult.Added;
        }
        catch (JsonException)
        {
            return ClaudeConnectResult.InvalidJson;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Diagnostics.AppLog.Write($"[Claude] configuration not written: {ex.Message}");
            return ClaudeConnectResult.WriteFailed;
        }
    }
}
