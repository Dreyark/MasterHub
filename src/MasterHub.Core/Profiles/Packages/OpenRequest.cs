using System;
using System.Collections.Generic;
using System.IO;

namespace MasterHub.Core.Profiles.Packages;

/// <summary>What kind of file the app was asked to open.</summary>
public enum OpenKind
{
    Profile,
    IconPack,
    Plugin
}

/// <summary>A file the app was asked to open (double-click in Explorer, "Open with").</summary>
public static class OpenRequest
{
    private const string IconPackExtension = ".streamDeckIconPack";
    private const string PluginExtension = ".streamDeckPlugin";

    /// <summary>Which of the types the app opens this name is; <c>null</c> for any other.</summary>
    public static OpenKind? KindOf(string path)
    {
        if (path.EndsWith(ProfilePackageService.Extension, StringComparison.OrdinalIgnoreCase)) return OpenKind.Profile;
        if (path.EndsWith(IconPackExtension, StringComparison.OrdinalIgnoreCase)) return OpenKind.IconPack;
        if (path.EndsWith(PluginExtension, StringComparison.OrdinalIgnoreCase)) return OpenKind.Plugin;
        return null;
    }

    /// <summary>The first argument that is an existing file of those types, as a full path. <c>null</c> when there is none.</summary>
    public static string? PackagePath(IEnumerable<string>? args)
    {
        foreach (var arg in args ?? Array.Empty<string>())
        {
            string text = arg?.Trim().Trim('"') ?? "";
            if (text.StartsWith('-') || KindOf(text) == null) continue;
            try
            {
                string full = Path.GetFullPath(text);
                if (File.Exists(full)) return full;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        return null;
    }
}
