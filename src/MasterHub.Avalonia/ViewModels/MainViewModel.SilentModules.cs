using MasterHub.Core.Devices;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>Modules that are plugged in but do not answer: the banner that names them, and the button that restarts one (T-34 #13, T-35 #7).</summary>
public partial class MainViewModel
{
    private readonly Dictionary<string, long> _silentBanners = new();
    private string? _restartingModule;

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    /// <summary>One banner for each module that stopped answering. It goes away when the module answers or is taken off; one that the user
    /// closed does not come back until then.</summary>
    private void ReportSilentModules(IReadOnlyList<string> silent)
    {
        foreach (string name in _silentBanners.Keys.Where(n => !silent.Contains(n) && n != _restartingModule).ToList())
        {
            Canvas.Notices.Dismiss(_silentBanners[name]);
            _silentBanners.Remove(name);
        }

        foreach (string name in silent)
        {
            if (name == _restartingModule || _silentBanners.ContainsKey(name)) continue;
            string text = Text("Notice_ModuleSilent",
                "{0} does not respond. Take the module off the base and put it back, or restart it here: Windows will ask for permission.");
            var button = new NoticeButton(Text("Diag_Restart", "Restart module"), () => _ = RestartModuleAsync(name));
            _silentBanners[name] = Canvas.Notices.Post(NoticeLevel.Error, string.Format(text, name), "silent:" + name, button).Id;
        }
    }

    /// <summary>The user clicked "Restart module". One at a time; the result is told in a banner.</summary>
    internal async Task RestartModuleAsync(string name)
    {
        if (_restartingModule != null) return;
        _restartingModule = name;
        string key = "restart:" + name;
        Canvas.Notices.Post(NoticeLevel.Info, string.Format(Text("Notice_ModuleRestarting", "Restarting {0}…"), name), key);

        ModuleRestartResult result;
        try { result = await _deviceService.RestartModuleAsync(name); }
        catch (Exception ex)
        {
            MasterHub.Core.Diagnostics.AppLog.Write($"Restarting a module failed: {ex.Message}");
            result = ModuleRestartResult.Failed;
        }
        finally { _restartingModule = null; }

        var (level, text) = result switch
        {
            ModuleRestartResult.Answers => (NoticeLevel.Info, Text("Notice_ModuleRestarted", "{0} works again.")),
            ModuleRestartResult.NotNeeded => (NoticeLevel.Info, Text("Notice_ModuleRestartNotNeeded", "{0} does not need a restart any more.")),
            ModuleRestartResult.Declined => (NoticeLevel.Warning, Text("Notice_ModuleRestartDeclined", "{0} was not restarted: Windows did not get permission.")),
            ModuleRestartResult.StillSilent => (NoticeLevel.Error,
                Text("Notice_ModuleStillSilent", "{0} was restarted but still does not respond. Take the module off the base and put it back.")),
            _ => (NoticeLevel.Error, Text("Notice_ModuleRestartFailed", "Windows could not restart {0}. Take the module off the base and put it back."))
        };
        long told = Canvas.Notices.Post(level, string.Format(text, name), key).Id;
        if (result == ModuleRestartResult.StillSilent)
        {
            // after a restart that did not help, one banner says so instead of two
            if (_silentBanners.TryGetValue(name, out long old)) Canvas.Notices.Dismiss(old);
            _silentBanners[name] = told;
        }
        UpdateConnectionState();
    }
}
