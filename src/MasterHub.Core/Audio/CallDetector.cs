using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MasterHub.Core.Audio;

/// <summary>
/// Tells whether the programs that are recording the default microphone right now make it a call (T-18): Zoom, Teams, Discord, Slack,
/// Webex, Skype, or a browser (a web call). Pure: the list of programs comes from the audio service. Program names are compared without path
/// and <c>.exe</c>, ignoring case.
/// </summary>
public static class CallDetector
{
    private static readonly string[] CallApps =
    {
        "zoom", "teams", "ms-teams", "msteams", "discord", "discordptb", "discordcanary", "slack", "webex", "webexmta", "ciscocollabhost", "atmgr",
        "skype", "skypeapp", "lync"
    };

    private static readonly string[] Browsers =
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore"
    };

    /// <summary>The name of the first program in <paramref name="microphoneUsers"/> that makes a call, or <c>null</c> when none does.</summary>
    public static string? Detect(IEnumerable<string>? microphoneUsers)
    {
        if (microphoneUsers == null) return null;

        foreach (string raw in microphoneUsers)
        {
            string name = Normalize(raw);
            if (name.Length == 0) continue;
            if (CallApps.Contains(name) || Browsers.Contains(name)) return name;
        }
        return null;
    }

    public static string Normalize(string? process)
    {
        string name = Path.GetFileName((process ?? "").Trim());
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return name.ToLowerInvariant();
    }
}
