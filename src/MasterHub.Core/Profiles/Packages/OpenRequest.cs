using System;
using System.Collections.Generic;
using System.IO;

namespace MasterHub.Core.Profiles.Packages;

/// <summary>A profile package the app was asked to open (double-click in Explorer, "Open with").</summary>
public static class OpenRequest
{
    /// <summary>The first argument that is an existing <c>.mhdeck</c> file, as a full path. <c>null</c> when there is none.</summary>
    public static string? PackagePath(IEnumerable<string>? args)
    {
        foreach (var arg in args ?? Array.Empty<string>())
        {
            string text = arg?.Trim().Trim('"') ?? "";
            if (text.StartsWith('-') || !text.EndsWith(ProfilePackageService.Extension, StringComparison.OrdinalIgnoreCase)) continue;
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
