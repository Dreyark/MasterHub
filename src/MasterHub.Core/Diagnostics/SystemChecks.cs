using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Native;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;

namespace MasterHub.Core.Diagnostics;

/// <summary>What the checks look at on this PC (a fake in tests).</summary>
public interface ISystemProbe
{
    /// <summary>MasterHub modules the USB bus shows.</summary>
    int VisibleModules();
    bool IsPortListening(int port);
    NodeResolution FindNode();
    string? FindBrowser();
    bool HasRtss();
    bool DpapiRoundTrip();
    bool AutostartEnabled();
    bool OfficialAppRunning();
}

/// <summary>
/// The self-checks of the Diagnostics page and of <c>masterhub-cli doctor</c> (T-29). Each one asks the same code the
/// feature itself uses. <see cref="DoctorCheck.Key"/> lets the window show a translated title and hint;
/// <see cref="DoctorCheck.Detail"/> holds only data (a version, a path, a count).
/// </summary>
public static class SystemChecks
{
    public static int PluginPort => TestCopy.PluginPort;

    public static IReadOnlyList<DoctorCheck> Run(ISystemProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        var checks = new List<DoctorCheck>();

        Add("Usb", "A module is visible on USB", () =>
        {
            int count = probe.VisibleModules();
            return (count > 0 ? CheckStatus.Ok : CheckStatus.Warning, count.ToString());
        });

        Add("OfficialApp", "The official MasterHUB app is not running", () =>
            (probe.OfficialAppRunning() ? CheckStatus.Warning : CheckStatus.Ok, null));

        Add("PluginPort", "The plugin host listens", () =>
            (probe.IsPortListening(PluginPort) ? CheckStatus.Ok : CheckStatus.Warning, "127.0.0.1:" + PluginPort));

        Add("Node", "Node.js for plugins", () =>
        {
            var node = probe.FindNode();
            return node.Problem == NodeProblem.None
                ? (CheckStatus.Ok, $"{node.Version} {node.Path}".Trim())
                : (CheckStatus.Warning, node.Path == null ? null : $"{node.Version} {node.Path}".Trim());
        });

        Add("Browser", "Edge or Chrome for HTML plugins", () =>
        {
            string? browser = probe.FindBrowser();
            return (browser != null ? CheckStatus.Ok : CheckStatus.Warning, browser);
        });

        Add("Rtss", "RTSS for the game FPS key", () => (probe.HasRtss() ? CheckStatus.Ok : CheckStatus.Warning, null));

        Add("Dpapi", "Windows can protect saved passwords", () => (probe.DpapiRoundTrip() ? CheckStatus.Ok : CheckStatus.Failed, null));

        // off is a choice, not a problem
        Add("Autostart", "Start with Windows", () => (CheckStatus.Ok, probe.AutostartEnabled() ? "on" : "off"));

        return checks;

        void Add(string key, string title, Func<(CheckStatus, string?)> run)
        {
            try
            {
                var (status, detail) = run();
                checks.Add(new DoctorCheck(status, title, detail, key));
            }
            catch (Exception ex)
            {
                checks.Add(new DoctorCheck(CheckStatus.Failed, title, ex.GetType().Name, key));
            }
        }
    }
}

/// <summary>The real PC.</summary>
public sealed class SystemProbe : ISystemProbe
{
    private readonly ISecretProtectionService _secrets;
    private readonly IStartupService _startup;

    private readonly Func<int> _visibleModules;

    /// <param name="visibleModules">Counts the modules of a deck that is not on USB (the test copy).</param>
    public SystemProbe(ISecretProtectionService? secrets = null, IStartupService? startup = null, Func<int>? visibleModules = null)
    {
        _visibleModules = visibleModules ?? (() => MasterHubUsbTransport.ScanDevices().Count);
        _secrets = secrets ?? new SecretProtectionService();
        _startup = startup ?? new WindowsStartupService();
    }

    public int VisibleModules() => _visibleModules();

    public bool IsPortListening(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    public NodeResolution FindNode() => NodeResolver.Resolve(RealNodeFileSystem.Instance, NodeResolver.DefaultRequiredMajor);

    public string? FindBrowser() => StreamDeckPluginHost.FindBrowserExecutable();

    public bool HasRtss() => SystemMonitorService.IsRtssRunning();

    public bool DpapiRoundTrip()
    {
        const string sample = "masterhub-check";
        string? stored = _secrets.Protect(sample);
        // Protect falls back to the plain text when DPAPI fails (B-03), so the prefix is what proves it worked
        return stored != null && stored.StartsWith("enc:v1:", StringComparison.Ordinal) && _secrets.Unprotect(stored) == sample;
    }

    public bool AutostartEnabled() => _startup.IsRunAtStartupEnabled();

    public bool OfficialAppRunning() => ProcessHelper.IsProcessRunning("MasterHUB");
}
