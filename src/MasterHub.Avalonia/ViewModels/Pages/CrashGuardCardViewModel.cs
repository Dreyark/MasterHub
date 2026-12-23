using System;
using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Devices;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>
/// Settings → Crash recovery (T-35): whether MasterHub is started again, in the tray, after a real crash. The switch is saved in
/// <c>settings.json</c>, where the crash guard process reads it; everything else in the settings is left as it is.
/// </summary>
public sealed partial class CrashGuardCardViewModel : ObservableObject
{
    private readonly IProfileService _profiles;
    private readonly CrashReportStore _reports;
    private bool _loading;

    public CrashGuardCardViewModel(IProfileService profiles, CrashReportStore? reports = null)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));
        _reports = reports ?? new CrashReportStore();

        _loading = true;
        RestartAfterCrash = _profiles.GetAppSettings().RestartAfterCrash;
        HandDeckBackOnExit = _profiles.GetAppSettings().HandDeckBackOnExit;
        _loading = false;

        var last = _reports.Load();
        LastCrashText = last == null
            ? LocalizationService.Instance.GetString("Crash_CardNone", "No crash has been recorded.")
            : string.Format(LocalizationService.Instance.GetString("Crash_CardLast", "Last crash: {0}."), last.TimeUtc.ToLocalTime().ToString("g"));
    }

    [ObservableProperty]
    private bool _restartAfterCrash;

    /// <summary>After closing the app the deck shows its own animation instead of staying dark (T-35 #5).</summary>
    [ObservableProperty]
    private bool _handDeckBackOnExit;

    partial void OnHandDeckBackOnExitChanged(bool value)
    {
        if (_loading) return;

        var settings = _profiles.GetAppSettings();
        if (settings.HandDeckBackOnExit == value) return;
        settings.HandDeckBackOnExit = value;
        _profiles.SaveAppSettings(settings);
    }

    /// <summary>When the last crash was (from the report), or that there was none.</summary>
    public string LastCrashText { get; }

    partial void OnRestartAfterCrashChanged(bool value)
    {
        if (_loading) return;

        // change only this switch: other cards own the rest of the settings
        var settings = _profiles.GetAppSettings();
        if (settings.RestartAfterCrash == value) return;
        settings.RestartAfterCrash = value;
        _profiles.SaveAppSettings(settings);
    }
}
