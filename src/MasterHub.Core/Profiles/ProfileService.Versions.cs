using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Profiles.Backup;

namespace MasterHub.Core.Profiles;

/// <summary>
/// The way back to an earlier version (T-32). An older version does not know the settings a newer one has added and leaves them out when it
/// saves, and the other way round an upgrade cannot be taken back. So the first start of a different version, newer or older, keeps the
/// profiles and settings exactly as the last one left them.
/// </summary>
public partial class ProfileService
{
    private readonly string _appVersion;

    /// <summary>Runs before anything is read or written. Does nothing on a new installation or when the same version starts again.</summary>
    private void KeepStateOfOtherVersion()
    {
        if (_appVersion.Length == 0) return;
        try
        {
            string before = LastVersionOnDisk();
            if (before == _appVersion) return;
            if (Backups.CreateSnapshot(VersionBackup.ReasonFor(before)) is { } kept)
                AppLog.Write($"[Profiles] first start of {_appVersion} after {(before.Length > 0 ? before : "an earlier version")}: kept as \"{kept.Name}\".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Write($"[Profiles] the state of the last version was not kept: {ex.Message}");
        }
    }

    /// <summary>Versions before 0.5 did not write <c>LastRunVersion</c>, but they noted whose "What's new" was seen.</summary>
    private string LastVersionOnDisk()
    {
        if (!File.Exists(_settingsFilePath)) return "";
        JsonObject? app;
        try { app = (JsonNode.Parse(File.ReadAllText(_settingsFilePath)) as JsonObject)?["AppSettings"] as JsonObject; }
        catch (JsonException) { return ""; }   // the file is set aside later; the backup keeps it as it is
        string Read(string name) => app?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "";
        return Read(nameof(AppSettingsModel.LastRunVersion)) is { Length: > 0 } last ? last : Read(nameof(AppSettingsModel.WhatsNewSeenVersion));
    }
}
