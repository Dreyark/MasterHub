using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Localization;
using MasterHub.Core.Models;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>One module on the Diagnostics page.</summary>
public sealed partial class DiagnosticsModuleViewModel : ObservableObject
{
    public DiagnosticsModuleViewModel(MasterHubModuleType module)
    {
        Module = module;
    }

    public MasterHubModuleType Module { get; }

    public string Name => NameOf(Module);

    public bool HasLights => ModuleTest.HasSomethingToShow(Module);

    /// <summary>The two reads the app makes anyway: fader positions and the base's orientation.</summary>
    public bool HasReads => Module is MasterHubModuleType.Fader5 or MasterHubModuleType.BaseStation;

    public bool ShowTest => IsConnected && HasLights;

    public bool ShowRead => IsConnected && HasReads;

    /// <summary>Only the key panel has positions to check.</summary>
    public bool ShowPositions => IsConnected && Module == MasterHubModuleType.KeyDeck15;

    /// <summary>The module's name when it is plugged in but does not answer; then it can be restarted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRestart))]
    private string? _silentName;

    public bool ShowRestart => SilentName != null;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private string _reads = "";

    partial void OnIsConnectedChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowTest));
        OnPropertyChanged(nameof(ShowRead));
        OnPropertyChanged(nameof(ShowPositions));
    }

    public void RefreshTexts() => OnPropertyChanged(nameof(Name));

    public static string NameOf(MasterHubModuleType module)
    {
        var loc = LocalizationService.Instance;
        return module switch
        {
            MasterHubModuleType.BaseStation => loc.GetString("Diag_Module_Base", "Base"),
            MasterHubModuleType.KeyDeck15 => loc.GetString("Diag_Module_Keys", "Keys"),
            MasterHubModuleType.Fader5 => loc.GetString("Diag_Module_Faders", "Faders"),
            MasterHubModuleType.RollerDial => loc.GetString("Diag_Module_Rollers", "Rollers"),
            MasterHubModuleType.Knob3 => loc.GetString("Diag_Module_Knobs", "Knobs"),
            MasterHubModuleType.DialDisplay => loc.GetString("Diag_Module_Dial", "Dial"),
            _ => module.ToString()
        };
    }
}

/// <summary>One self-check, with a translated title and, when something is wrong, what to do.</summary>
public sealed class DiagnosticsCheckViewModel
{
    public DiagnosticsCheckViewModel(DoctorCheck check)
    {
        var loc = LocalizationService.Instance;
        Title = check.Key == null ? check.Title : Translate("Diag_Check_" + check.Key, check.Title);
        Detail = check.Detail switch
        {
            "on" => loc.GetString("Diag_On", "on"),
            "off" => loc.GetString("Diag_Off", "off"),
            _ => check.Detail ?? ""
        };
        IsOk = check.Status == CheckStatus.Ok;
        IsWarning = check.Status == CheckStatus.Warning;
        IsFailed = check.Status == CheckStatus.Failed;
        Hint = IsOk || check.Key == null ? "" : Translate("Diag_Hint_" + check.Key, "");
    }

    // keys built from the check's name; DiagnosticsTests proves that each of them exists
    private static string Translate(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    public string Title { get; }
    public string Detail { get; }
    public string Hint { get; }
    public bool HasHint => Hint.Length > 0;
    public bool IsOk { get; }
    public bool IsWarning { get; }
    public bool IsFailed { get; }
}
