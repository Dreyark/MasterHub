using MasterHub.Core.Localization;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MasterHub.Core.SystemControl;
using SkiaSharp;
using Svg.Skia;

namespace MasterHub.Core.Integrations.StreamDeck;

/// <summary>
/// Zarządca wtyczek Elgato Stream Deck (.streamDeckPlugin) w MasterHub.
/// Obsługuje instalację, rekonstrukcję szyfrowanych manifestów Elgato DRM, cykl życia procesów, WebSocket oraz konwersję klatek do 72x72 JPEG.
/// </summary>
public sealed partial class StreamDeckPluginHost : IStreamDeckPluginHost
{
    private readonly StreamDeckWebSocketServer _server;
    private readonly string _pluginsDirectory;
    private readonly string _elgatoPluginsDirectory;
    private readonly ConcurrentDictionary<string, StreamDeckInstalledPlugin> _plugins = new();
    private readonly ConcurrentDictionary<string, Process> _runningProcesses = new();
    private readonly ConcurrentDictionary<string, int> _contextToKeyMap = new();
    private readonly ConcurrentDictionary<int, string> _keyToContextMap = new();
    private readonly ConcurrentDictionary<int, (string PluginUuid, string ActionUuid, string? SettingsJson)> _activeKeyAssignments = new();
    private bool _isDisposed;

    public int Port => _server.Port;
    public bool IsRunning => _server.IsRunning;
    public IReadOnlyList<StreamDeckInstalledPlugin> InstalledPlugins => _plugins.Values.ToList();

    public event Action<int, byte[]>? KeyImageUpdated;
    public event Action<int, string?>? KeyTitleUpdated;
    public event Action<int, int>? KeyStateUpdated;
    public event Action<int>? KeyAlertRequested;
    public event Action<int>? KeyOkRequested;
    public event Action<string>? PluginInstalled;
    public event Action<string, string>? PluginLogReceived;
    public event Action<int, string>? KeySettingsUpdated;
    public event Action<string, string>? GlobalSettingsUpdated;
    public event Action<string>? SwitchToProfileRequested;

    public StreamDeckPluginHost(int preferredPort = 28123, string? pluginsDirectory = null, string? elgatoPluginsDirectory = null)
    {
        _server = new StreamDeckWebSocketServer(preferredPort);
        _server.PluginFolderResolver = uuid => _plugins.TryGetValue(uuid, out var p) ? p.FolderPath : null;

        _pluginsDirectory = pluginsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MasterHub", "plugins");

        _elgatoPluginsDirectory = elgatoPluginsDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Elgato", "StreamDeck", "Plugins");

        EnsureDirectoryExists(_pluginsDirectory);

        // Usuń pozostałości po testowym Sample Plugin jeśli istnieją
        try
        {
            string sampleDir = Path.Combine(_pluginsDirectory, "com.test.sample.sdPlugin");
            if (Directory.Exists(sampleDir)) Directory.Delete(sampleDir, true);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        _server.PluginRegistered += OnPluginRegistered;
        _server.SetImageRequested += OnSetImageRequested;
        _server.SetTitleRequested += OnSetTitleRequested;
        _server.SetStateRequested += OnSetStateRequested;
        _server.ShowAlertRequested += OnShowAlertRequested;
        _server.ShowOkRequested += OnShowOkRequested;
        _server.OpenUrlRequested += OnOpenUrlRequested;
        _server.LogMessageReceived += (uuid, msg) => PluginLogReceived?.Invoke(uuid, msg);
        _server.SettingsUpdated += OnServerSettingsUpdated;
        _server.GlobalSettingsUpdated += (uuid, json) => GlobalSettingsUpdated?.Invoke(uuid, json);
        _server.SwitchToProfileRequested += prof => SwitchToProfileRequested?.Invoke(prof);
    }

    private void OnServerSettingsUpdated(string context, string settingsJson)
    {
        if (_contextToKeyMap.TryGetValue(context, out int keyIndex))
        {
            if (_activeKeyAssignments.TryGetValue(keyIndex, out var cur))
            {
                _activeKeyAssignments[keyIndex] = (cur.PluginUuid, cur.ActionUuid, settingsJson);
            }
            KeySettingsUpdated?.Invoke(keyIndex, settingsJson);
        }
        else if (context.StartsWith("key_", StringComparison.Ordinal))
        {
            _lateSettings[context] = settingsJson;   // that key is on another page or profile now: it gets them when it is back
        }
    }

    /// <summary>
    /// A plugin that has just started is told about its keys that are on the deck now. Only told: this runs while the app may be
    /// changing the page, so it must not decide which key is where.
    /// </summary>
    private void OnPluginRegistered(string pluginUuid, string registerEvent)
    {
        foreach (var (key, shown) in _activeKeyAssignments)
        {
            if (string.Equals(shown.PluginUuid, pluginUuid, StringComparison.OrdinalIgnoreCase) && _keyToContextMap.TryGetValue(key, out var context))
            {
                _ = _server.SendEventAsync(shown.PluginUuid, WillAppearMessage(key, shown.PluginUuid, shown.ActionUuid, context, shown.SettingsJson), keepForLater: false);
            }
        }
    }

    private static void EnsureDirectoryExists(string path)
    {
        try
        {
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    public void RefreshPlugins()
    {
        _plugins.Clear();

        // 1. Wtyczki MasterHub (%APPDATA%\MasterHub\plugins)
        ScanPluginsInDirectory(_pluginsDirectory);

        // 2. Oficjalne wtyczki Elgato Stream Deck (%APPDATA%\Elgato\StreamDeck\Plugins): only read, that folder belongs to another app
        if (Directory.Exists(_elgatoPluginsDirectory))
        {
            ScanPluginsInDirectory(_elgatoPluginsDirectory, readOnly: true);
        }
    }

    /// <param name="readOnly">The folder belongs to another program: nothing is written there, and a plugin MasterHub has itself wins.</param>
    private void ScanPluginsInDirectory(string baseDir, bool readOnly = false)
    {
        try
        {
            var directories = Directory.GetDirectories(baseDir);
            foreach (var dir in directories)
            {
                string folderName = Path.GetFileName(dir);
                if (folderName.StartsWith(StagingPrefix, StringComparison.Ordinal)) continue;   // a package being unpacked
                if (folderName.Contains("sample", StringComparison.OrdinalIgnoreCase) ||
                    folderName.Contains("com.test.sample", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string pluginUuid = folderName.EndsWith(".sdPlugin", StringComparison.OrdinalIgnoreCase)
                    ? folderName[..^9]
                    : folderName;

                if (pluginUuid.Equals("com.test.sample", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (readOnly && _plugins.ContainsKey(pluginUuid)) continue;

                try
                {
                    string manifestPath = Path.Combine(dir, "manifest.json");
                    StreamDeckManifest? manifest = null;
                    if (!File.Exists(manifestPath) || IsEncryptedElgatoManifest(manifestPath))
                    {
                        manifest = ReconstructManifest(dir, pluginUuid, readOnly);
                    }
                    else
                    {
                        string json = File.ReadAllText(manifestPath);
                        try
                        {
                            manifest = JsonSerializer.Deserialize<StreamDeckManifest>(json, new JsonSerializerOptions
                            {
                                PropertyNameCaseInsensitive = true
                            });
                        }
                        catch
                        {
                            manifest = ReconstructManifest(dir, pluginUuid, readOnly);
                        }
                    }

                    if (manifest == null) continue;

                    string? codePath = manifest.CodePathWin ?? manifest.CodePath;
                    if (string.IsNullOrWhiteSpace(codePath))
                    {
                        string[] jsCandidates = { Path.Combine("bin", "plugin.js"), "plugin.js", "index.js", Path.Combine("dist", "index.js") };
                        foreach (var js in jsCandidates)
                        {
                            if (File.Exists(Path.Combine(dir, js))) { codePath = js; break; }
                        }
                        if (string.IsNullOrWhiteSpace(codePath))
                        {
                            string[] htmlCandidates = { "code.html", "index.html", "plugin.html" };
                            foreach (var h in htmlCandidates)
                            {
                                if (File.Exists(Path.Combine(dir, h))) { codePath = h; break; }
                            }
                        }
                        if (string.IsNullOrWhiteSpace(codePath))
                        {
                            var exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories);
                            if (exes.Length > 0) codePath = Path.GetRelativePath(dir, exes[0]);
                        }
                    }

                    bool isHtml = !string.IsNullOrEmpty(codePath) && (codePath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || codePath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
                    bool isNode = !isHtml && (manifest.Nodejs != null || (codePath != null && codePath.EndsWith(".js", StringComparison.OrdinalIgnoreCase)));
                    string execPath = "";
                    string? htmlPath = null;

                    if (isHtml)
                    {
                        htmlPath = Path.Combine(dir, codePath!);
                    }
                    else if (!isNode && !string.IsNullOrEmpty(codePath))
                    {
                        execPath = Path.Combine(dir, codePath);
                    }

                    string? iconPath = null;
                    if (!string.IsNullOrEmpty(manifest.Icon))
                    {
                        string candidate = Path.Combine(dir, manifest.Icon);
                        if (File.Exists(candidate)) iconPath = candidate;
                        else if (File.Exists(candidate + ".png")) iconPath = candidate + ".png";
                        else if (File.Exists(candidate + "@2x.png")) iconPath = candidate + "@2x.png";
                        else if (File.Exists(candidate + ".svg")) iconPath = candidate + ".svg";
                    }

                    var installed = new StreamDeckInstalledPlugin
                    {
                        PluginUuid = pluginUuid,
                        Name = !string.IsNullOrEmpty(manifest.Name) ? manifest.Name : pluginUuid,
                        Author = manifest.Author,
                        Version = manifest.Version,
                        Description = manifest.Description,
                        FolderPath = dir,
                        ExecutablePath = execPath,
                        IconPath = iconPath,
                        IsNodeJs = isNode,
                        IsHtml = isHtml,
                        HtmlEntryPath = htmlPath,
                        IsRunning = _runningProcesses.ContainsKey(pluginUuid),
                        IsEnabled = true,
                        IsReadOnly = readOnly,
                        Manifest = manifest
                    };

                    _plugins[pluginUuid] = installed;
                }
                catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write($"[Plugins] a plugin folder could not be read: {ex.Message}"); }
            }
        }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Write($"[Plugins] the plugin folder could not be scanned: {ex.Message}"); }
    }

    public async Task<StreamDeckInstalledPlugin?> InstallPluginPackageAsync(string packageFilePath)
    {
        if (!File.Exists(packageFilePath)) return null;

        try
        {
            using var archive = ZipFile.OpenRead(packageFilePath);
            // Wybieramy najpłycej położony manifest (a nie pierwszy z brzegu, np. z node_modules).
            var manifestEntry = archive.Entries
                .Where(e => e.FullName.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName.Count(c => c == '/' || c == '\\'))
                .FirstOrDefault();
            var enEntry = archive.Entries
                .Where(e => e.FullName.EndsWith("en.json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName.Count(c => c == '/' || c == '\\'))
                .FirstOrDefault();
            if (manifestEntry == null && enEntry == null) return null;

            var anchorEntry = manifestEntry ?? enEntry!;
            string entryFullName = anchorEntry.FullName.Replace('\\', '/');

            string targetDir;
            if (entryFullName.Contains('/'))
            {
                string topDirName = entryFullName[..entryFullName.IndexOf('/')];
                if (!topDirName.EndsWith(".sdPlugin", StringComparison.OrdinalIgnoreCase))
                {
                    topDirName += ".sdPlugin";
                }
                targetDir = Path.Combine(_pluginsDirectory, topDirName);
            }
            else
            {
                string safeName = Path.GetFileNameWithoutExtension(packageFilePath);
                if (!safeName.EndsWith(".sdPlugin", StringComparison.OrdinalIgnoreCase))
                {
                    safeName += ".sdPlugin";
                }
                targetDir = Path.Combine(_pluginsDirectory, safeName);
            }

            // Ochrona przed path traversal (zip-slip): katalog docelowy musi leżeć wewnątrz katalogu pluginów.
            string pluginsRoot = Path.GetFullPath(_pluginsDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            targetDir = Path.GetFullPath(targetDir);
            if (!targetDir.StartsWith(pluginsRoot, StringComparison.OrdinalIgnoreCase) ||
                targetDir.Length <= pluginsRoot.Length)
            {
                return null;
            }

            string folderName = Path.GetFileName(targetDir);
            string pluginUuid = folderName.EndsWith(".sdPlugin", StringComparison.OrdinalIgnoreCase)
                ? folderName[..^9]
                : folderName;

            // The package is unpacked into a folder of its own first (inside the plugin folder, so it is on the same drive). The installed version is touched only when everything was
            // written, so a broken package or a full disk leaves it as it was.
            string stagingRoot = Path.Combine(_pluginsDirectory, StagingPrefix + Guid.NewGuid().ToString("N"));
            try
            {
                string unpackedDir = Path.Combine(stagingRoot, "new");

                // off the caller's thread: a big plugin takes seconds to unpack, and the caller is often the window
                await Task.Run(() => UnpackPlugin(archive, unpackedDir, skipTopFolder: entryFullName.Contains('/')));

                string manifestPath = Path.Combine(unpackedDir, "manifest.json");
                if (!File.Exists(manifestPath) || IsEncryptedElgatoManifest(manifestPath))
                {
                    ReconstructManifest(unpackedDir, pluginUuid, readOnly: false);
                }

                bool wasRunning = _runningProcesses.ContainsKey(pluginUuid);
                await StopPluginAsync(pluginUuid);   // its files are locked while it runs
                bool swapped = await SwapFoldersAsync(unpackedDir, targetDir, Path.Combine(stagingRoot, ReplacedFolder, folderName));
                if (!swapped)
                {
                    Diagnostics.AppLog.Write($"[Plugins] {pluginUuid} not updated: its folder is in use. The installed version was kept.");
                    if (wasRunning && Directory.Exists(targetDir)) _ = StartPluginAsync(pluginUuid);
                    throw new PluginInUseException(_plugins.TryGetValue(pluginUuid, out var kept) ? kept.Name : pluginUuid);
                }
            }
            finally
            {
                CleanStaging(stagingRoot);
            }

            RefreshPlugins();

            var installed = _plugins.Values.FirstOrDefault(p =>
                p.FolderPath.Equals(targetDir, StringComparison.OrdinalIgnoreCase) ||
                p.PluginUuid.Equals(pluginUuid, StringComparison.OrdinalIgnoreCase));

            if (installed != null)
            {
                PluginInstalled?.Invoke(installed.PluginUuid);
            }

            return installed;
        }
        catch (Exception ex) when (ex is not PluginInUseException)
        {
            AppLog.Ignored(ex);
            return null;
        }
    }

    private const string StagingPrefix = ".staging-";

    /// <summary>Folder inside a staging folder that holds the version an update replaces, until the new one is in its place.</summary>
    private const string ReplacedFolder = "old";

    /// <summary>
    /// Ends an update: a version that was set aside and has nothing in its place goes back, and then the staging folder is deleted. While
    /// it cannot go back the staging folder stays, because it holds the only copy; the next start of the app tries again.
    /// </summary>
    private void CleanStaging(string stagingRoot)
    {
        try
        {
            string replaced = Path.Combine(stagingRoot, ReplacedFolder);
            foreach (string old in Directory.Exists(replaced) ? Directory.GetDirectories(replaced) : Array.Empty<string>())
            {
                string home = Path.Combine(_pluginsDirectory, Path.GetFileName(old));
                if (!Directory.Exists(home)) MoveFolder(old, home);
            }
            if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, true);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    /// <summary>Finishes updates that were cut off (a crash, a power cut, files in use). Only at the start, when none is running.</summary>
    private void FinishInterruptedUpdates()
    {
        try
        {
            foreach (string staging in Directory.GetDirectories(_pluginsDirectory, StagingPrefix + "*")) CleanStaging(staging);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    /// <summary>Moves a folder as a whole; replaced by tests to play a folder that is in use.</summary>
    internal Action<string, string> MoveFolder { get; set; } = Directory.Move;

    private static void UnpackPlugin(ZipArchive archive, string targetDir, bool skipTopFolder)
    {
        Directory.CreateDirectory(targetDir);
        string targetRoot = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            string entryRelPath = entry.FullName.Replace('\\', '/');
            if (skipTopFolder)
            {
                int slashIdx = entryRelPath.IndexOf('/');
                if (slashIdx >= 0) entryRelPath = entryRelPath[(slashIdx + 1)..];
            }

            if (string.IsNullOrEmpty(entryRelPath) || entryRelPath.EndsWith('/')) continue;

            string fullDestPath = Path.GetFullPath(Path.Combine(targetRoot, entryRelPath.Replace('/', Path.DirectorySeparatorChar)));
            if (!fullDestPath.StartsWith(targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                // Wpis próbujący wyjść poza katalog pluginu (np. "..\..\evil.dll") - pomijamy.
                continue;
            }
            string? destDir = Path.GetDirectoryName(fullDestPath);
            if (destDir != null && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            entry.ExtractToFile(fullDestPath, overwrite: true);
        }
    }

    /// <summary>
    /// Puts <paramref name="newDir"/> in the place of <paramref name="targetDir"/>. A folder is moved as a whole or not at all, so
    /// the installed plugin is never left half replaced. A process that was just stopped may hold its files for a moment: a few tries.
    /// </summary>
    private async Task<bool> SwapFoldersAsync(string newDir, string targetDir, string oldDir)
    {
        bool hadOld = Directory.Exists(targetDir);
        if (hadOld)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(oldDir)!);
            if (!await TryMoveFolderAsync(targetDir, oldDir)) return false;
        }
        if (await TryMoveFolderAsync(newDir, targetDir)) return true;
        if (hadOld && !await TryMoveFolderAsync(oldDir, targetDir))
            AppLog.Write($"[Plugins] The previous version waits in {oldDir} and is put back at the next start.");
        return false;
    }

    private async Task<bool> TryMoveFolderAsync(string from, string to)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                MoveFolder(from, to);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 9)
                {
                    AppLog.Ignored(ex);
                    return false;
                }
                await Task.Delay(150);
            }
        }
    }

    public async Task<bool> UninstallPluginAsync(string pluginUuid)
    {
        if (_plugins.TryGetValue(pluginUuid, out var candidate) && candidate.IsReadOnly) return false;   // the Elgato app's plugin

        if (_plugins.TryRemove(pluginUuid, out var plugin))
        {
            await StopPluginAsync(pluginUuid);
            try
            {
                if (Directory.Exists(plugin.FolderPath))
                {
                    Directory.Delete(plugin.FolderPath, true);
                }
                RefreshPlugins();
                return true;
            }
            catch
            {
                // Usunięcie katalogu się nie powiodło (np. zablokowany plik) - przywróć wpis na liście.
                RefreshPlugins();
            }
        }
        return false;
    }

    private static bool IsEncryptedElgatoManifest(string manifestPath)
    {
        try
        {
            if (!File.Exists(manifestPath)) return false;
            using var fs = File.OpenRead(manifestPath);
            if (fs.Length < 8) return false;
            byte[] header = new byte[8];
            int read = fs.Read(header, 0, 8);
            if (read >= 8 &&
                header[0] == 0x45 && header[1] == 0x4C && header[2] == 0x47 &&
                header[3] == 0x41 && header[4] == 0x54 && header[5] == 0x4F)
            {
                return true;
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        return false;
    }

    private readonly ConcurrentDictionary<string, (DateTime FolderTimeUtc, StreamDeckManifest Manifest)> _reconstructed = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The manifest made up for a plugin whose own one is encrypted, missing or unreadable. In MasterHub's own folder it is
    /// written next to the plugin; in a folder of another program (<paramref name="readOnly"/>) it is only kept in memory.
    /// </summary>
    private StreamDeckManifest? ReconstructManifest(string pluginDir, string pluginUuid, bool readOnly)
    {
        if (!readOnly)
        {
            var made = BuildManifestFromFiles(pluginDir, pluginUuid);
            if (made == null) return null;
            try
            {
                File.WriteAllText(Path.Combine(pluginDir, "manifest.json"), JsonSerializer.Serialize(made, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            return made;
        }

        // reading every script of the plugin takes a while: once per run, unless its folder changed
        var changed = Directory.GetLastWriteTimeUtc(pluginDir);
        if (_reconstructed.TryGetValue(pluginDir, out var known) && known.FolderTimeUtc == changed) return known.Manifest;
        var manifest = BuildManifestFromFiles(pluginDir, pluginUuid);
        if (manifest != null) _reconstructed[pluginDir] = (changed, manifest);
        return manifest;
    }

    private static StreamDeckManifest? BuildManifestFromFiles(string pluginDir, string pluginUuid)
    {
        try
        {
            var manifest = new StreamDeckManifest
            {
                Name = "",
                Description = "",
                Category = "",
                Author = pluginUuid.StartsWith("com.elgato", StringComparison.OrdinalIgnoreCase) ? "Elgato" : "Stream Deck",
                Version = "1.0.0",
                SDKVersion = 2
            };

            // 1. Sprawdź pliki lokalizacyjne (en.json, de.json, etc.)
            string enPath = Path.Combine(pluginDir, "en.json");
            if (!File.Exists(enPath))
            {
                var candidateEn = Directory.GetFiles(pluginDir, "*.json")
                    .FirstOrDefault(f => !Path.GetFileName(f).Equals("manifest.json", StringComparison.OrdinalIgnoreCase) &&
                                         !Path.GetFileName(f).Equals("package.json", StringComparison.OrdinalIgnoreCase));
                if (candidateEn != null) enPath = candidateEn;
            }

            var actionsDict = new Dictionary<string, (string Name, string? Tooltip, string? Icon)>(StringComparer.OrdinalIgnoreCase);

            if (File.Exists(enPath))
            {
                try
                {
                    string json = File.ReadAllText(enPath);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("Name", out var nameProp)) manifest.Name = nameProp.GetString() ?? "";
                    if (root.TryGetProperty("Description", out var descProp)) manifest.Description = descProp.GetString() ?? "";
                    if (root.TryGetProperty("Category", out var catProp)) manifest.Category = catProp.GetString() ?? "";
                    if (root.TryGetProperty("Author", out var authProp)) manifest.Author = authProp.GetString() ?? manifest.Author;

                    foreach (var prop in root.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Object && prop.Name.Contains('.'))
                        {
                            string actionUuid = prop.Name;
                            string? actName = prop.Value.TryGetProperty("Name", out var an) ? an.GetString() : null;
                            string? actTooltip = prop.Value.TryGetProperty("Tooltip", out var at) ? at.GetString() : null;

                            if (string.IsNullOrWhiteSpace(actName))
                            {
                                int lastDot = actionUuid.LastIndexOf('.');
                                actName = lastDot >= 0 ? FormatIdentifierToTitle(actionUuid[(lastDot + 1)..]) : actionUuid;
                            }

                            actionsDict[actionUuid] = (actName, actTooltip, null);
                        }
                    }
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            }

            // 2. Jeśli brakuje nazwy / kategorii, wyprowadź z pluginUuid
            if (string.IsNullOrWhiteSpace(manifest.Name))
            {
                int lastDot = pluginUuid.LastIndexOf('.');
                manifest.Name = lastDot >= 0 ? FormatIdentifierToTitle(pluginUuid[(lastDot + 1)..]) : pluginUuid;
            }
            if (string.IsNullOrWhiteSpace(manifest.Category))
            {
                manifest.Category = manifest.Name;
            }

            // 3. Sprawdź wersję z package.json
            string pkgPath = Path.Combine(pluginDir, "package.json");
            if (!File.Exists(pkgPath)) pkgPath = Path.Combine(pluginDir, "bin", "package.json");
            if (File.Exists(pkgPath))
            {
                try
                {
                    using var pkgDoc = JsonDocument.Parse(File.ReadAllText(pkgPath));
                    if (pkgDoc.RootElement.TryGetProperty("version", out var verProp))
                    {
                        manifest.Version = verProp.GetString() ?? manifest.Version;
                    }
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            }

            // 4. Wykryj punkt wejścia (CodePath, Nodejs, HTML, EXE)
            string[] jsCandidates = { Path.Combine("bin", "plugin.js"), "plugin.js", "index.js", Path.Combine("dist", "index.js") };
            foreach (var js in jsCandidates)
            {
                if (File.Exists(Path.Combine(pluginDir, js)))
                {
                    manifest.CodePath = js.Replace('\\', '/');
                    manifest.CodePathWin = js.Replace('\\', '/');
                    manifest.Nodejs = new StreamDeckNodejs { Version = "20" };
                    break;
                }
            }

            if (manifest.Nodejs == null)
            {
                string[] htmlCandidates = { "code.html", "index.html", "plugin.html" };
                foreach (var h in htmlCandidates)
                {
                    if (File.Exists(Path.Combine(pluginDir, h)))
                    {
                        manifest.CodePath = h;
                        manifest.CodePathWin = h;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(manifest.CodePath))
                {
                    var htmls = Directory.GetFiles(pluginDir, "*.html")
                        .Where(f => !Path.GetFileName(f).Contains("inspector", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(f).Contains("pi", StringComparison.OrdinalIgnoreCase))
                        .ToList();
                    if (htmls.Count > 0)
                    {
                        string relHtml = Path.GetRelativePath(pluginDir, htmls[0]).Replace('\\', '/');
                        manifest.CodePath = relHtml;
                        manifest.CodePathWin = relHtml;
                    }
                }
            }

            if (manifest.Nodejs == null && string.IsNullOrEmpty(manifest.CodePath))
            {
                var exes = Directory.GetFiles(pluginDir, "*.exe", SearchOption.AllDirectories);
                if (exes.Length > 0)
                {
                    string relExe = Path.GetRelativePath(pluginDir, exes[0]).Replace('\\', '/');
                    manifest.CodePath = relExe;
                    manifest.CodePathWin = relExe;
                }
            }

            // 5. Przeszukaj pliki js w poszukiwaniu dodatkowych UUID akcji (np. UUID:"com.elgato...")
            try
            {
                var jsFiles = Directory.GetFiles(pluginDir, "*.js", SearchOption.AllDirectories);
                foreach (var jsFile in jsFiles)
                {
                    string jsCode = File.ReadAllText(jsFile);
                    var matches = Regex.Matches(jsCode, @"UUID\s*:\s*[""'](?<uuid>[a-zA-Z0-9_\-\.]+)[""']");
                    foreach (Match m in matches)
                    {
                        string foundUuid = m.Groups["uuid"].Value;
                        if (foundUuid.Contains('.') && !actionsDict.ContainsKey(foundUuid))
                        {
                            int lastDot = foundUuid.LastIndexOf('.');
                            string actName = lastDot >= 0 ? FormatIdentifierToTitle(foundUuid[(lastDot + 1)..]) : foundUuid;
                            actionsDict[foundUuid] = (actName, null, null);
                        }
                    }
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

            // 6. Przeszukaj katalogi w imgs/actions/ oraz ea/
            string imgsActionsDir = Path.Combine(pluginDir, "imgs", "actions");
            if (Directory.Exists(imgsActionsDir))
            {
                foreach (var actionSubDir in Directory.GetDirectories(imgsActionsDir))
                {
                    string subDirName = Path.GetFileName(actionSubDir);
                    bool alreadyCovered = actionsDict.Keys.Any(k => k.EndsWith(subDirName, StringComparison.OrdinalIgnoreCase));
                    if (!alreadyCovered)
                    {
                        string candidateUuid = $"{pluginUuid}.{subDirName}";
                        actionsDict[candidateUuid] = (FormatIdentifierToTitle(subDirName), null, null);
                    }
                }
            }

            // 7. Znajdź ikonę główną wtyczki
            string[] pluginIconCandidates =
            {
                Path.Combine("imgs", "plugin", "marketplace.png"),
                Path.Combine("imgs", "plugin", "category-icon.png"),
                Path.Combine("imgs", "plugin", "category-icon.svg"),
                Path.Combine("pluginIcon.png"),
                Path.Combine("icon.png"),
                Path.Combine("imgs", "icon.png")
            };

            foreach (var cand in pluginIconCandidates)
            {
                if (File.Exists(Path.Combine(pluginDir, cand)))
                {
                    manifest.Icon = cand.Replace('\\', '/');
                    break;
                }
            }

            // 8. Znajdź ikony dla akcji
            foreach (var kv in actionsDict.ToList())
            {
                string actionUuid = kv.Key;
                string actName = kv.Value.Name;
                string? actTooltip = kv.Value.Tooltip;
                string? foundIcon = FindBestActionIcon(pluginDir, actionUuid, manifest.Icon);

                actionsDict[actionUuid] = (actName, actTooltip, foundIcon);
            }

            manifest.Actions = actionsDict.Select(kv => new StreamDeckActionManifest
            {
                UUID = kv.Key,
                Name = kv.Value.Name,
                Tooltip = kv.Value.Tooltip,
                Icon = kv.Value.Icon ?? manifest.Icon
            }).ToList();

            return manifest;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatIdentifierToTitle(string identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return identifier;
        var parts = identifier.Split(new[] { '-', '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length > 0)
            {
                parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i][1..].ToLowerInvariant();
            }
        }
        return string.Join(" ", parts);
    }

    private static string? FindBestActionIcon(string pluginDir, string actionUuid, string fallbackPluginIcon)
    {
        int lastDot = actionUuid.LastIndexOf('.');
        string shortName = lastDot >= 0 ? actionUuid[(lastDot + 1)..] : actionUuid;

        string[] iconCandidatePaths =
        {
            Path.Combine("imgs", "actions", shortName, "icon.svg"),
            Path.Combine("imgs", "actions", shortName, "icon.png"),
            Path.Combine("imgs", "actions", shortName, $"{shortName}.svg"),
            Path.Combine("imgs", "actions", shortName, $"{shortName}.png"),
            Path.Combine("imgs", "actions", $"{shortName}.svg"),
            Path.Combine("imgs", "actions", $"{shortName}.png"),
            Path.Combine("imgs", $"{shortName}.png")
        };

        foreach (var relCand in iconCandidatePaths)
        {
            if (File.Exists(Path.Combine(pluginDir, relCand)))
            {
                return relCand.Replace('\\', '/');
            }
        }

        var nameMappings = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["next"] = new[] { Path.Combine("imgs", "actions", "slides", "next-slide.svg"), Path.Combine("imgs", "actions", "slides", "next-slide.png") },
            ["prev"] = new[] { Path.Combine("imgs", "actions", "slides", "previous-slide.svg"), Path.Combine("imgs", "actions", "slides", "previous-slide.png") },
            ["first"] = new[] { Path.Combine("imgs", "actions", "slides", "first-slide.svg"), Path.Combine("imgs", "actions", "slides", "first-slide.png") },
            ["last"] = new[] { Path.Combine("imgs", "actions", "slides", "last-slide.svg"), Path.Combine("imgs", "actions", "slides", "last-slide.png") },
            ["slide-navigation"] = new[] { Path.Combine("imgs", "actions", "slides", "icon.svg"), Path.Combine("imgs", "actions", "slides", "icon.png") },
            ["start-stop-slideshow"] = new[] { Path.Combine("imgs", "actions", "slideshow", "start-stop-slideshow.svg"), Path.Combine("imgs", "actions", "slideshow", "icon.svg") },
            ["play"] = new[] { Path.Combine("imgs", "actions", "slideshow", "start-stop-slideshow.svg"), Path.Combine("imgs", "actions", "slideshow", "icon.svg") },
            ["load"] = new[] { Path.Combine("imgs", "actions", "slideshow", "icon.svg"), Path.Combine("imgs", "actions", "slideshow", "icon.png") },
            ["toggle-slide-navigate"] = new[] { Path.Combine("imgs", "actions", "presentation-overview", "icon.svg"), Path.Combine("imgs", "actions", "presentation-overview", "icon.png") }
        };

        if (nameMappings.TryGetValue(shortName, out var mappedCandidates))
        {
            foreach (var cand in mappedCandidates)
            {
                if (File.Exists(Path.Combine(pluginDir, cand)))
                {
                    return cand.Replace('\\', '/');
                }
            }
        }

        string imgsActionsDir = Path.Combine(pluginDir, "imgs", "actions");
        if (Directory.Exists(imgsActionsDir))
        {
            try
            {
                var files = Directory.GetFiles(imgsActionsDir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var match = files.FirstOrDefault(f => Path.GetFileName(f).Contains(shortName, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return Path.GetRelativePath(pluginDir, match).Replace('\\', '/');
                }
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        if (!string.IsNullOrEmpty(fallbackPluginIcon) && File.Exists(Path.Combine(pluginDir, fallbackPluginIcon)))
        {
            return fallbackPluginIcon;
        }

        return null;
    }

    public Task StartAsync()
    {
        if (!_server.IsRunning)
        {
            _server.Start();
        }

        KillOrphanedPluginProcesses();
        FinishInterruptedUpdates();

        RefreshPlugins();

        return Task.CompletedTask;
    }

    private void KillOrphanedPluginProcesses()
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'node.exe'");
            using var objects = searcher.Get();
            foreach (ManagementObject obj in objects)
            {
                try
                {
                    string? cmdLine = obj["CommandLine"]?.ToString();
                    if (!string.IsNullOrEmpty(cmdLine))
                    {
                        bool isPluginProcess = cmdLine.Contains("MasterHub", StringComparison.OrdinalIgnoreCase) ||
                                               cmdLine.Contains(".sdPlugin", StringComparison.OrdinalIgnoreCase) ||
                                               cmdLine.Contains("-pluginUUID", StringComparison.OrdinalIgnoreCase);

                        if (isPluginProcess && uint.TryParse(obj["ProcessId"]?.ToString(), out uint pid))
                        {
                            try
                            {
                                using var proc = Process.GetProcessById((int)pid);
                                if (!proc.HasExited)
                                {
                                    proc.Kill(true);
                                }
                            }
                            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
                        }
                    }
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    public async Task StopAsync()
    {
        StopCpuWatchdog();
        foreach (var uuid in _runningProcesses.Keys.ToList())
        {
            await StopPluginAsync(uuid);
        }
        _server.Dispose();
    }

    private readonly ConcurrentDictionary<string, Lazy<Task>> _starts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Starts a plugin once, however many of its keys ask at the same time: they all wait for the same start.</summary>
    public async Task StartPluginAsync(string pluginUuid)
    {
        var start = _starts.GetOrAdd(pluginUuid, uuid => new Lazy<Task>(() => StartPluginCoreAsync(uuid)));
        try
        {
            await start.Value;
        }
        finally
        {
            _starts.TryRemove(new KeyValuePair<string, Lazy<Task>>(pluginUuid, start));
        }
    }

    private async Task StartPluginCoreAsync(string pluginUuid)
    {
        if (!_server.IsRunning)
        {
            _server.Start();
        }

        if (_server.IsPluginConnected(pluginUuid)) return;
        if (!_plugins.TryGetValue(pluginUuid, out var plugin)) return;
        if (!_runningProcesses.ContainsKey(pluginUuid) && !EnsureCanRun(pluginUuid)) return;   // T-31 f: say why, do not fail silently
        EnsureCpuWatchdog();   // T-31 a

        if (!_runningProcesses.ContainsKey(pluginUuid))
        {
            string appInfoJson = JsonSerializer.Serialize(new
            {
                application = new
                {
                    font = "Segoe UI",
                    language = "en",
                    platform = "windows",
                    platformVersion = Environment.OSVersion.Version.ToString(),
                    version = "6.5.0"
                },
                plugin = new
                {
                    uuid = pluginUuid,
                    version = plugin.Version
                },
                devicePixelRatio = 2,
                devices = new[]
                {
                    new
                    {
                        id = "masterhub-keydeck-15",
                        name = "MasterHub Keydeck 15",
                        size = new { columns = 5, rows = 3 },
                        type = 0
                    },
                    new
                    {
                        id = "masterhub-keydeck-plus",
                        name = "MasterHub Keydeck Plus",
                        size = new { columns = 4, rows = 2 },
                        type = 7
                    }
                }
            });

            string escapedInfo = appInfoJson.Replace("\"", "\\\"");
            string cliArgs = $"-port {Port} -pluginUUID \"{pluginUuid}\" -registerEvent registerPlugin -info \"{escapedInfo}\"";

            ProcessStartInfo psi;

            if (plugin.IsNodeJs)
            {
                // T-31 b: the Node.js the plugin asks for (its Nodejs.Version), including one MasterHub downloaded with consent
                var node = NodeResolver.Resolve(RealNodeFileSystem.Instance, NodeResolver.RequiredMajor(plugin.Manifest.Nodejs?.Version));
                string? nodePath = node.Problem == NodeProblem.None ? node.Path : null;
                if (nodePath == null)
                {
                    PluginLogReceived?.Invoke(pluginUuid, node.Problem == NodeProblem.TooOld
                        ? ServiceText.Of("PluginNodeOld", node.RequiredMajor, node.Version)
                        : ServiceText.Of("PluginNoNode"));
                    return;
                }

                string? scriptPath = plugin.Manifest.CodePathWin ?? plugin.Manifest.CodePath;
                string fullScriptPath = Path.Combine(plugin.FolderPath, scriptPath ?? "index.js");

                psi = new ProcessStartInfo
                {
                    FileName = nodePath,
                    Arguments = $"\"{fullScriptPath}\" {cliArgs}",
                    WorkingDirectory = plugin.FolderPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
            }
            else if (plugin.IsHtml)
            {
                string? browserPath = FindBrowserExecutable();
                if (browserPath == null)
                {
                    PluginLogReceived?.Invoke(pluginUuid, ServiceText.Of("PluginNoBrowser"));
                    return;
                }

                string entryFile = !string.IsNullOrEmpty(plugin.HtmlEntryPath)
                    ? string.Join('/', Path.GetRelativePath(plugin.FolderPath, plugin.HtmlEntryPath).Split('\\', '/').Select(Uri.EscapeDataString))
                    : "code.html";

                string runnerHtml = $@"<!DOCTYPE html>
<html>
<head><meta charset=""utf-8""></head>
<body>
<iframe id=""pluginFrame"" src=""{entryFile}"" style=""display:none;width:0;height:0;border:0;""></iframe>
<script>
var frame = document.getElementById('pluginFrame');
var connected = false;
function initPlugin() {{
    if (connected) return;
    try {{
        var win = frame.contentWindow;
        if (win && typeof win.connectElgatoStreamDeckSocket === 'function') {{
            connected = true;
            win.connectElgatoStreamDeckSocket({Port}, {JsonSerializer.Serialize(pluginUuid)}, 'registerPlugin', {JsonSerializer.Serialize(appInfoJson)});
            return;
        }}
    }} catch (e) {{}}
    setTimeout(initPlugin, 100);
}}
frame.onload = initPlugin;
setTimeout(initPlugin, 250);
</script>
</body>
</html>";
                _server.SetRunnerPage(pluginUuid, runnerHtml);

                string tempUserData = Path.Combine(Path.GetTempPath(), "MasterHub", "edge_sd_plugins", pluginUuid);
                try { Directory.CreateDirectory(tempUserData); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

                string runnerUrl = _server.PluginUrl(pluginUuid, StreamDeckWebSocketServer.RunnerPageName);
                string args = $"--headless --disable-gpu --remote-debugging-port=0 --user-data-dir=\"{tempUserData}\" --no-first-run --no-default-browser-check \"{runnerUrl}\"";

                psi = new ProcessStartInfo
                {
                    FileName = browserPath,
                    Arguments = args,
                    WorkingDirectory = plugin.FolderPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
            }
            else
            {
                if (!File.Exists(plugin.ExecutablePath))
                {
                    return;
                }

                psi = new ProcessStartInfo
                {
                    FileName = plugin.ExecutablePath,
                    Arguments = cliArgs,
                    WorkingDirectory = plugin.FolderPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
            }

            try
            {
                var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                process.OutputDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data)) PluginLogReceived?.Invoke(pluginUuid, e.Data);
                };
                process.ErrorDataReceived += (_, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data)) PluginLogReceived?.Invoke(pluginUuid, $"[ERR] {e.Data}");
                };
                process.Exited += (_, _) => ForgetProcess(pluginUuid, process);

                if (process.Start())
                {
                    ChildProcessTracker.AddProcess(process);
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    _runningProcesses[pluginUuid] = process;
                    plugin.IsRunning = true;
                    if (process.HasExited) ForgetProcess(pluginUuid, process);   // it ended before it was noted down
                }
            }
            catch (Exception ex)
            {
                PluginLogReceived?.Invoke(pluginUuid, ServiceText.Of("PluginStartError", ex.Message));
            }
        }

        // Poczekaj na połączenie i rejestrację wtyczki przez WebSocket (do 3 sekund)
        var sw = Stopwatch.StartNew();
        while (!_server.IsPluginConnected(pluginUuid) && sw.ElapsedMilliseconds < 3000)
        {
            await Task.Delay(50);
        }
    }

    /// <summary>Removes the entry of a process that ended, but only while the entry is about that very process.</summary>
    private void ForgetProcess(string pluginUuid, Process process)
    {
        if (!_runningProcesses.TryRemove(new KeyValuePair<string, Process>(pluginUuid, process))) return;
        if (_plugins.TryGetValue(pluginUuid, out var plugin)) plugin.IsRunning = false;
    }

    public async Task StopPluginAsync(string pluginUuid)
    {
        _starts.TryRemove(pluginUuid, out _);   // a start that still waits for this plugin must not stand in for the next one
        try
        {
            await _server.ClosePluginSocketAsync(pluginUuid);
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

        if (_runningProcesses.TryRemove(pluginUuid, out var proc))
        {
            try
            {
                if (!proc.HasExited)
                {
                    using var grace = new CancellationTokenSource(TimeSpan.FromMilliseconds(150));
                    try { await proc.WaitForExitAsync(grace.Token); }
                    catch (OperationCanceledException)
                    {
                        proc.Kill(true);
                        // its files are free only once it is really gone
                        using var killed = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        try { await proc.WaitForExitAsync(killed.Token); } catch (OperationCanceledException swallowed) { AppLog.Ignored(swallowed); }
                    }
                }
                proc.Dispose();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }

        if (_plugins.TryGetValue(pluginUuid, out var plugin))
        {
            plugin.IsRunning = false;
            try
            {
                // a page that older versions wrote here; now it is served from memory
                string runnerPath = Path.Combine(plugin.FolderPath, "_masterhub_runner.html");
                if (File.Exists(runnerPath)) File.Delete(runnerPath);
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
    }

    internal static string? FindBrowserExecutable()
    {
        string[] paths =
        {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
        };

        return paths.FirstOrDefault(File.Exists);
    }

    public async Task SendWillAppearAsync(int keyIndex, string pluginUuid, string actionUuid, string? settingsJson = null)
    {
        string context = Bind(keyIndex, pluginUuid, actionUuid);
        // settings saved by an inspector window or by the plugin itself while this key was not on the deck
        bool hasLate = _lateSettings.TryRemove(context, out string? late);
        if (hasLate) settingsJson = late;
        _activeKeyAssignments[keyIndex] = (pluginUuid, actionUuid, settingsJson);
        _server.AssociateContext(context, pluginUuid, actionUuid, settingsJson);
        if (hasLate) KeySettingsUpdated?.Invoke(keyIndex, late!);
        if (_keyStates.Get(keyIndex) is > 0 and var state) KeyStateUpdated?.Invoke(keyIndex, state);

        // not kept for a plugin that is still starting: OnPluginRegistered tells it what is on the deck by then
        await _server.SendEventAsync(pluginUuid, WillAppearMessage(keyIndex, pluginUuid, actionUuid, context, settingsJson), keepForLater: false);
    }

    private object WillAppearMessage(int keyIndex, string pluginUuid, string actionUuid, string context, string? settingsJson)
    {
        bool showTitle = true;
        if (_plugins.TryGetValue(pluginUuid, out var plugin))
        {
            var actionManifest = plugin.Manifest.Actions.FirstOrDefault(a => a.UUID.Equals(actionUuid, StringComparison.OrdinalIgnoreCase));
            if (actionManifest != null && actionManifest.States.Count > 0)
            {
                showTitle = actionManifest.States[PluginKeyStates.Clamp(_keyStates.Get(keyIndex), actionManifest.States.Count)].ShowTitle;
            }
        }

        return new
        {
            @event = "willAppear",
            action = actionUuid,
            context = context,
            device = "masterhub-keydeck-15",
            payload = new
            {
                controller = "Keypad",
                settings = ParseJsonOrEmpty(settingsJson),
                coordinates = new { column = keyIndex % 5, row = keyIndex / 5 },
                state = _keyStates.Get(keyIndex),
                isInMultiAction = false,
                title = "",
                titleParameters = new
                {
                    fontFamily = "",
                    fontSize = 9,
                    fontStyle = "",
                    fontUnderline = false,
                    showTitle = showTitle,
                    titleAlignment = "bottom",
                    titleColor = "#ffffff"
                }
            }
        };
    }

    public async Task SendWillDisappearAsync(int keyIndex, string pluginUuid, string actionUuid)
    {
        _activeKeyAssignments.TryRemove(keyIndex, out _);
        string context = ContextOf(keyIndex, pluginUuid, actionUuid);
        int state = _keyStates.Get(keyIndex);
        // from here on a late message of this key no longer reaches the key that takes its place
        if (_keyToContextMap.TryGetValue(keyIndex, out var bound) && bound == context) Unbind(keyIndex);
        var msg = new
        {
            @event = "willDisappear",
            action = actionUuid,
            context = context,
            device = "masterhub-keydeck-15",
            payload = new
            {
                controller = "Keypad",
                coordinates = new { column = keyIndex % 5, row = keyIndex / 5 },
                state,
                isInMultiAction = false
            }
        };

        await _server.SendEventAsync(pluginUuid, msg, keepForLater: false);
    }

    public async Task SendKeyDownAsync(int keyIndex, string pluginUuid, string actionUuid, string? settingsJson = null)
    {
        string context = ContextOf(keyIndex, pluginUuid, actionUuid);
        _pressedContexts[keyIndex] = context;
        var msg = new
        {
            @event = "keyDown",
            action = actionUuid,
            context = context,
            device = "masterhub-keydeck-15",
            payload = new
            {
                controller = "Keypad",
                settings = ParseJsonOrEmpty(settingsJson),
                coordinates = new { column = keyIndex % 5, row = keyIndex / 5 },
                state = _keyStates.Get(keyIndex),
                userDesiredState = 0,
                isInMultiAction = false
            }
        };

        await _server.SendEventAsync(pluginUuid, msg);
    }

    public async Task SendKeyUpAsync(int keyIndex, string pluginUuid, string actionUuid, string? settingsJson = null)
    {
        string context = _pressedContexts.TryRemove(keyIndex, out var pressed) ? pressed : ContextOf(keyIndex, pluginUuid, actionUuid);
        // T-31 d: a multi-state action moves to its next state after the key-up (unless it disables automatic states)
        var (stateCount, disableAutomatic) = StatesOf(pluginUuid, actionUuid);
        bool stateChanged = false;
        int reported = 0, current = 0;
        if (_contextToKeyMap.ContainsKey(context))   // the key is still on the deck
            (reported, current) = _keyStates.AfterKeyUp(keyIndex, stateCount, disableAutomatic, out stateChanged);
        var msg = new
        {
            @event = "keyUp",
            action = actionUuid,
            context = context,
            device = "masterhub-keydeck-15",
            payload = new
            {
                controller = "Keypad",
                settings = ParseJsonOrEmpty(settingsJson),
                coordinates = new { column = keyIndex % 5, row = keyIndex / 5 },
                state = reported,
                userDesiredState = 0,
                isInMultiAction = false
            }
        };

        await _server.SendEventAsync(pluginUuid, msg);
        if (stateChanged) KeyStateUpdated?.Invoke(keyIndex, current);
    }

    public async Task SendDialRotateAsync(int dialIndex, string pluginUuid, string actionUuid, int ticks, bool pressed, string? settingsJson = null)
    {
        string context = $"dial_{dialIndex}";
        await _server.SendDialRotateAsync(pluginUuid, context, actionUuid, ticks, pressed, ParseJsonOrEmpty(settingsJson));
    }

    public async Task SendDialPressAsync(int dialIndex, string pluginUuid, string actionUuid, bool isDown, string? settingsJson = null)
    {
        string context = $"dial_{dialIndex}";
        await _server.SendDialPressAsync(pluginUuid, context, actionUuid, isDown, ParseJsonOrEmpty(settingsJson));
    }

    public async Task SendTouchTapAsync(int dialIndex, string pluginUuid, string actionUuid, float x, float y, bool hold, string? settingsJson = null)
    {
        string context = $"dial_{dialIndex}";
        await _server.SendTouchTapAsync(pluginUuid, context, actionUuid, x, y, hold, ParseJsonOrEmpty(settingsJson));
    }

    public async Task SendTitleParametersDidChangeAsync(int keyIndex, string pluginUuid, string actionUuid, string title, string? font = null, int? fontSize = null, string? fontColor = null)
    {
        string context = ContextOf(keyIndex, pluginUuid, actionUuid);
        await _server.SendTitleParametersDidChangeAsync(pluginUuid, context, actionUuid, title, font, fontSize, fontColor);
    }

    public async Task SendDeviceDidConnectAsync(string deviceId, string deviceName, int type, int cols, int rows)
    {
        foreach (var plugin in _plugins.Values)
        {
            await _server.SendDeviceDidConnectAsync(plugin.PluginUuid, deviceId, deviceName, type, cols, rows);
        }
    }

    public async Task SendDeviceDidDisconnectAsync(string deviceId)
    {
        foreach (var plugin in _plugins.Values)
        {
            await _server.SendDeviceDidDisconnectAsync(plugin.PluginUuid, deviceId);
        }
    }

    public async Task SendSystemDidWakeUpAsync()
    {
        foreach (var plugin in _plugins.Values)
        {
            await _server.SendSystemDidWakeUpAsync(plugin.PluginUuid);
        }
    }

    public async Task SendApplicationDidLaunchAsync(string application)
    {
        foreach (var plugin in _plugins.Values)
        {
            await _server.SendApplicationDidLaunchAsync(plugin.PluginUuid, application);
        }
    }

    public async Task SendApplicationDidTerminateAsync(string application)
    {
        foreach (var plugin in _plugins.Values)
        {
            await _server.SendApplicationDidTerminateAsync(plugin.PluginUuid, application);
        }
    }

    private static object ParseJsonOrEmpty(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new { };
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch
        {
            return new { };
        }
    }

    /// <summary>The key on the deck a context belongs to, or -1: a context of a key that is not shown now belongs to no key.</summary>
    private int ResolveContextToKey(string context) => _contextToKeyMap.TryGetValue(context, out int index) ? index : -1;

    private void OnSetImageRequested(string context, string? imageString, string? pluginUuid)
    {
        if (string.IsNullOrEmpty(imageString)) return;

        int keyIndex = ResolveContextToKey(context);
        if (keyIndex < 0 || keyIndex >= 15) return;

        try
        {
            byte[]? jpegBytes = ConvertToKeyJpeg(imageString, pluginUuid);
            if (jpegBytes != null && jpegBytes.Length > 0)
            {
                KeyImageUpdated?.Invoke(keyIndex, jpegBytes);
            }
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    private byte[]? ConvertToKeyJpeg(string imageString, string? pluginUuid)
    {
        try
        {
            SKBitmap? sourceBmp = null;
            SKSvg? svg = null;

            string trimmed = imageString.Trim();

            if (trimmed.StartsWith("data:image/svg+xml", StringComparison.OrdinalIgnoreCase))
            {
                int commaIdx = trimmed.IndexOf(',');
                if (commaIdx >= 0)
                {
                    string header = trimmed[..commaIdx];
                    string rawData = trimmed[(commaIdx + 1)..];
                    string svgXml;
                    if (header.Contains(";base64", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            byte[] bytes = Convert.FromBase64String(rawData);
                            svgXml = Encoding.UTF8.GetString(bytes);
                        }
                        catch
                        {
                            svgXml = Uri.UnescapeDataString(rawData);
                        }
                    }
                    else
                    {
                        svgXml = Uri.UnescapeDataString(rawData);
                    }
                    svg = new SKSvg();
                    svg.FromSvg(svgXml);
                }
            }
            else if (trimmed.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            {
                int commaIdx = trimmed.IndexOf(',');
                if (commaIdx >= 0)
                {
                    string base64Data = trimmed[(commaIdx + 1)..];
                    byte[] rawBytes = Convert.FromBase64String(base64Data);
                    sourceBmp = SKBitmap.Decode(rawBytes);
                }
            }
            else if (trimmed.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("<svg"))
            {
                svg = new SKSvg();
                svg.FromSvg(trimmed);
            }
            else if (File.Exists(trimmed))
            {
                if (trimmed.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                {
                    svg = new SKSvg();
                    svg.Load(trimmed);
                }
                else
                {
                    sourceBmp = SKBitmap.Decode(trimmed);
                }
            }
            else if (!string.IsNullOrEmpty(pluginUuid) && _plugins.TryGetValue(pluginUuid, out var plugin))
            {
                string[] candidates =
                {
                    Path.Combine(plugin.FolderPath, trimmed),
                    Path.Combine(plugin.FolderPath, trimmed + ".png"),
                    Path.Combine(plugin.FolderPath, trimmed + "@2x.png"),
                    Path.Combine(plugin.FolderPath, trimmed + ".svg"),
                    Path.Combine(plugin.FolderPath, trimmed + "@2x.svg")
                };

                foreach (var cand in candidates)
                {
                    if (File.Exists(cand))
                    {
                        if (cand.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                        {
                            svg = new SKSvg();
                            svg.Load(cand);
                        }
                        else
                        {
                            sourceBmp = SKBitmap.Decode(cand);
                        }
                        break;
                    }
                }
            }

            if (sourceBmp == null && svg?.Picture == null)
            {
                // Fallback: próba zdekodowania czystego base64
                try
                {
                    byte[] rawBytes = Convert.FromBase64String(trimmed);
                    sourceBmp = SKBitmap.Decode(rawBytes);
                    if (sourceBmp == null)
                    {
                        string asText = Encoding.UTF8.GetString(rawBytes);
                        if (asText.Contains("<svg", StringComparison.OrdinalIgnoreCase))
                        {
                            svg = new SKSvg();
                            svg.FromSvg(asText);
                        }
                    }
                }
                catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
            }

            if (sourceBmp == null && svg?.Picture == null)
            {
                svg?.Dispose();
                return null;
            }

            try
            {
                using var surface = SKSurface.Create(new SKImageInfo(72, 72, SKColorType.Rgba8888, SKAlphaType.Premul));
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Black);

                if (sourceBmp != null)
                {
                    var destRect = new SKRect(0, 0, 72, 72);
                    using var paint = new SKPaint { IsAntialias = true };
                    canvas.DrawBitmap(sourceBmp, destRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
                }
                else if (svg?.Picture != null)
                {
                    float cullW = svg.Picture.CullRect.Width;
                    float cullH = svg.Picture.CullRect.Height;
                    if (cullW > 0 && cullH > 0)
                    {
                        float scale = Math.Min(72f / cullW, 72f / cullH);
                        float dx = (72f - cullW * scale) / 2f;
                        float dy = (72f - cullH * scale) / 2f;
                        canvas.Translate(dx, dy);
                        canvas.Scale(scale);
                    }
                    canvas.DrawPicture(svg.Picture);
                }

                using var snapshot = surface.Snapshot();
                using var encoded = MasterHub.Core.Rendering.JpegEncoding.Encode(snapshot, 90);
                return encoded.ToArray();
            }
            finally
            {
                sourceBmp?.Dispose();
                svg?.Dispose();
            }
        }
        catch
        {
            return null;
        }
    }

    private void OnSetTitleRequested(string context, string? title)
    {
        int keyIndex = ResolveContextToKey(context);
        if (keyIndex >= 0 && keyIndex < 15)
        {
            KeyTitleUpdated?.Invoke(keyIndex, title);
        }
    }

    private void OnSetStateRequested(string context, int state)
    {
        int keyIndex = ResolveContextToKey(context);
        if (keyIndex >= 0 && keyIndex < 15)
        {
            // T-31 d: any number of states; the index is kept inside the states the action defines
            int count = _activeKeyAssignments.TryGetValue(keyIndex, out var a) ? StatesOf(a.PluginUuid, a.ActionUuid).Count : 0;
            KeyStateUpdated?.Invoke(keyIndex, _keyStates.Set(keyIndex, state, count > 0 ? count : int.MaxValue));
        }
    }

    private void OnShowAlertRequested(string context)
    {
        int keyIndex = ResolveContextToKey(context);
        if (keyIndex >= 0 && keyIndex < 15)
        {
            KeyAlertRequested?.Invoke(keyIndex);
        }
    }

    private void OnShowOkRequested(string context)
    {
        int keyIndex = ResolveContextToKey(context);
        if (keyIndex >= 0 && keyIndex < 15)
        {
            KeyOkRequested?.Invoke(keyIndex);
        }
    }

    /// <summary>Only web addresses: Windows would run anything else (a program, a file on a share, a protocol of another app).</summary>
    internal static bool IsWebAddress(string? url, out string address)
    {
        address = "";
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        address = uri.AbsoluteUri;
        return true;
    }

    private void OnOpenUrlRequested(string url)
    {
        if (!IsWebAddress(url, out string address)) return;
        try
        {
            Process.Start(new ProcessStartInfo { FileName = address, UseShellExecute = true });
        }
        catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    public StreamDeckActionManifest? GetActionManifest(string pluginUuid, string actionUuid)
    {
        if (_plugins.TryGetValue(pluginUuid, out var plugin))
        {
            return plugin.Manifest.Actions.FirstOrDefault(a => a.UUID.Equals(actionUuid, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    public StreamDeckInstalledPlugin? GetPlugin(string pluginUuid)
    {
        _plugins.TryGetValue(pluginUuid, out var plugin);
        return plugin;
    }

    public string? GetPropertyInspectorPath(string pluginUuid, string? actionUuid = null)
    {
        if (!_plugins.TryGetValue(pluginUuid, out var plugin)) return null;

        if (!string.IsNullOrEmpty(actionUuid))
        {
            var action = plugin.Manifest?.Actions?.FirstOrDefault(a => string.Equals(a.UUID, actionUuid, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(action?.PropertyInspectorPath))
            {
                string cand = Path.Combine(plugin.FolderPath, action.PropertyInspectorPath);
                if (File.Exists(cand)) return action.PropertyInspectorPath.Replace('\\', '/');
            }
        }

        if (!string.IsNullOrEmpty(plugin.Manifest?.PropertyInspectorPath))
        {
            string cand = Path.Combine(plugin.FolderPath, plugin.Manifest.PropertyInspectorPath);
            if (File.Exists(cand)) return plugin.Manifest.PropertyInspectorPath.Replace('\\', '/');
        }

        string[] commonCandidates = { "pi/pi.html", "pi.html", "propertyInspector.html", "propertyinspector.html", "index.html" };
        foreach (var c in commonCandidates)
        {
            if (File.Exists(Path.Combine(plugin.FolderPath, c))) return c;
        }

        return null;
    }

    public bool OpenPropertyInspector(int keyIndex, string pluginUuid, string actionUuid, string? currentSettingsJson = null)
    {
        string? piRel = GetPropertyInspectorPath(pluginUuid, actionUuid);
        if (string.IsNullOrEmpty(piRel)) return false;

        if (!_server.IsRunning)
        {
            _server.Start();
        }

        _ = StartPluginAsync(pluginUuid);

        string context = keyIndex >= 0 ? Bind(keyIndex, pluginUuid, actionUuid) : $"preview_{Guid.NewGuid():N}";
        _server.AssociateContext(context, pluginUuid, actionUuid, currentSettingsJson);

        if (keyIndex >= 0)
        {
            if (_activeKeyAssignments.TryGetValue(keyIndex, out var cur))
            {
                _activeKeyAssignments[keyIndex] = (cur.PluginUuid, cur.ActionUuid, currentSettingsJson ?? cur.SettingsJson);
            }
            else
            {
                _activeKeyAssignments[keyIndex] = (pluginUuid, actionUuid, currentSettingsJson);
            }
        }

        string url = _server.PluginUrl(pluginUuid, piRel) + $"?context={context}&action={Uri.EscapeDataString(actionUuid)}";

        return LaunchPropertyInspectorWindow(url);
    }

    public bool OpenGlobalPropertyInspector(string pluginUuid)
    {
        if (!_plugins.TryGetValue(pluginUuid, out var plugin)) return false;
        string? defaultAction = plugin.Manifest?.Actions?.FirstOrDefault()?.UUID ?? pluginUuid;
        return OpenPropertyInspector(-1, pluginUuid, defaultAction, null);
    }

    public void OpenPluginFolder(string pluginUuid)
    {
        if (_plugins.TryGetValue(pluginUuid, out var plugin) && Directory.Exists(plugin.FolderPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = plugin.FolderPath, UseShellExecute = true });
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
    }

    private static bool LaunchPropertyInspectorWindow(string url)
    {
        try
        {
            string? browser = FindBrowserExecutable();
            if (!string.IsNullOrEmpty(browser))
            {
                string tempProfile = Path.Combine(Path.GetTempPath(), "MasterHub", "sd_inspector_profile");
                try { Directory.CreateDirectory(tempProfile); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

                var psi = new ProcessStartInfo
                {
                    FileName = browser,
                    Arguments = $"--app=\"{url}\" --window-size=520,680 --user-data-dir=\"{tempProfile}\" --no-first-run --no-default-browser-check",
                    UseShellExecute = false
                };
                var proc = Process.Start(psi);
                if (proc != null) ChildProcessTracker.AddProcess(proc);
                return true;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public async Task UpdateKeySettingsAsync(int keyIndex, string pluginUuid, string actionUuid, string settingsJson)
    {
        string context = Bind(keyIndex, pluginUuid, actionUuid);

        if (_activeKeyAssignments.TryGetValue(keyIndex, out var cur))
        {
            _activeKeyAssignments[keyIndex] = (cur.PluginUuid, cur.ActionUuid, settingsJson);
        }
        else
        {
            _activeKeyAssignments[keyIndex] = (pluginUuid, actionUuid, settingsJson);
        }

        await _server.UpdateKeySettingsAsync(context, pluginUuid, actionUuid, settingsJson);
    }

    public async Task UpdateGlobalSettingsAsync(string pluginUuid, string globalSettingsJson)
    {
        await _server.UpdateGlobalSettingsAsync(pluginUuid, globalSettingsJson);
    }

    public string? GetGlobalSettings(string pluginUuid) => _server.GetGlobalSettings(pluginUuid);

    public string? GetKeySettings(int keyIndex) =>
        _keyToContextMap.TryGetValue(keyIndex, out var context) ? _server.GetKeySettings(context) : null;

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        StopCpuWatchdog();

        foreach (var p in _runningProcesses.Values)
        {
            try
            {
                if (!p.HasExited) p.Kill(true);
                p.Dispose();
            }
            catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }
        }
        _runningProcesses.Clear();
        _server.Dispose();
    }
}
