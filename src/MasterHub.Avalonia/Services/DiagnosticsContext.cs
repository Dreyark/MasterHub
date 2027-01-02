using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.Services;

/// <summary>What the problem report says about this installation: version, a few switches and the plugins. No profile contents.</summary>
public static class DiagnosticsContext
{
    public static ReportContext Build(IProfileService profiles, IStreamDeckPluginHost plugins)
    {
        var app = profiles.GetAppSettings();
        var settings = new List<(string, string)>
        {
            ("Language", app.LanguageCode),
            ("Profiles", profiles.GetAllProfiles().Count.ToString()),
            ("Auto-switch profiles", app.AutoSwitchProfiles ? "on" : "off"),
            ("Restart after crash", app.RestartAfterCrash ? "on" : "off"),
            ("Update check", app.Updates.Enabled ? "on" : "off"),
            ("Values on the dial", app.ShowValuesOnDial ? "on" : "off"),
            ("Pressed keys light up", app.FlashPressedKeys ? "on" : "off"),
            ("Pictures sent in overlapping parts", app.OverlapPictures ? "on" : "off"),
            ("Volume popup for faders", app.VolumeOsdForFaders ? "on" : "off"),
            ("Plugin host", plugins.IsRunning ? "running, port " + plugins.Port : "stopped")
        };
        var installed = plugins.InstalledPlugins
            .Select(p => $"{p.Name} {p.Version} ({(p.IsRunning ? "running" : p.IsEnabled ? "stopped" : "disabled")})")
            .OrderBy(n => n).ToList();

        return new ReportContext(typeof(DiagnosticsContext).Assembly.GetName().Version?.ToString(3) ?? "?", settings, installed);
    }
}
