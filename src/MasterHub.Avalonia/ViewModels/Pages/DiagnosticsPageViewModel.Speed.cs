using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Models;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>The card about sending pictures (P-07): a measurement of the plain and the fast way, and the switch between them.</summary>
public sealed partial class DiagnosticsPageViewModel
{
    private readonly IProfileService? _profiles;

    /// <summary>The numbers of the last measurement; they stay until the next one.</summary>
    [ObservableProperty]
    private string _speedResult = "";

    public bool HasPictureSwitch => _profiles != null;

    /// <summary>Several parts of a picture on their way at once. Works from the next picture on.</summary>
    public bool OverlapPictures
    {
        get => _profiles?.GetAppSettings().OverlapPictures == true;
        set
        {
            if (_profiles == null || OverlapPictures == value) return;
            var settings = _profiles.GetAppSettings();
            settings.OverlapPictures = value;
            _profiles.SaveAppSettings(settings);
            if (_diagnostics.Hardware is { } hardware) hardware.OverlapPictures = value;
            OnPropertyChanged();
        }
    }

    [RelayCommand]
    public async Task MeasurePicturesAsync()
    {
        if (Modules.First(m => m.Module == MasterHubModuleType.KeyDeck15) is { IsConnected: false })
        {
            SpeedResult = Text("Diag_SpeedNoKeys", "The keys are not connected.");
            return;
        }

        PictureSpeed? speed = null;
        await RunTestAsync(
            async (hardware, token) => (speed = await PictureSpeedTest.RunAsync(hardware,
                round => _post(() => TestStatus = string.Format(Text("Diag_SpeedRunning", "Measuring: round {0} of {1}"), round, PictureSpeedTest.Rounds)), token)) != null,
            () => Text("Diag_SpeedDone", "Measurement finished."));
        if (speed is not { } s) return;

        SpeedResult = string.Join("\n",
            Line(Text("Diag_SpeedPanel", "Whole panel: {0} ms plain, {1} ms fast (slowest: {2} and {3} ms)"), s.PanelPlain, s.PanelFast),
            Line(Text("Diag_SpeedKey", "One key: {0} ms plain, {1} ms fast (slowest: {2} and {3} ms)"), s.KeyPlain, s.KeyFast),
            string.Format(Text("Diag_SpeedSearch", "Search for modules: {0} ms, every 2 seconds"), s.SearchMs.ToString("0.0")));
        AppLog.Write(System.FormattableString.Invariant($"Picture speed, median/slowest ms: panel plain {s.PanelPlain.Median:0.0}/{s.PanelPlain.Slowest:0.0}, fast {s.PanelFast.Median:0.0}/{s.PanelFast.Slowest:0.0}; key plain {s.KeyPlain.Median:0.0}/{s.KeyPlain.Slowest:0.0}, fast {s.KeyFast.Median:0.0}/{s.KeyFast.Slowest:0.0}; module search {s.SearchMs:0.0}."));
    }

    private static string Line(string text, PictureTimes plain, PictureTimes fast) => string.Format(text,
        plain.Median.ToString("0.0"), fast.Median.ToString("0.0"), plain.Slowest.ToString("0.0"), fast.Slowest.ToString("0.0"));
}
