using System;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Settings → Streamlabs Desktop: where it is, the token for another computer, and whether it answers.</summary>
public sealed partial class StreamlabsCardViewModel : ObservableObject, IDisposable
{
    private readonly IStreamlabsService _service;
    private readonly IProfileService _profiles;

    public StreamlabsCardViewModel(IStreamlabsService service, IProfileService profiles)
    {
        _service = service;
        _profiles = profiles;

        var settings = profiles.GetStreamlabsSettings();
        _host = settings.Host;
        _port = settings.Port.ToString();
        _token = settings.ApiToken;

        _service.ConnectionStateChanged += OnConnectionChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
    }

    [ObservableProperty]
    private string _host;

    [ObservableProperty]
    private string _port;

    [ObservableProperty]
    private string _token;

    [ObservableProperty]
    private string _status = "";

    public bool IsConnected => _service.IsConnected;

    public string ConnectionText => IsConnected
        ? Text("Streamlabs_StatusConnected", "Connected to Streamlabs Desktop")
        : Text("Streamlabs_StatusDisconnected", "Disconnected from Streamlabs Desktop");

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    private void OnConnectionChanged(bool connected) => Dispatcher.UIThread.Post(RefreshConnection);

    private void OnLanguageChanged(string language) => Dispatcher.UIThread.Post(RefreshConnection);

    private void RefreshConnection()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(ConnectionText));
    }

    /// <summary>Stores what is typed; false (with a message) for a port that is none.</summary>
    private bool Store()
    {
        if (!int.TryParse(Port.Trim(), out int port) || port is < 1 or > 65535)
        {
            Status = Text("Streamlabs_BadPort", "The port is a number from 1 to 65535.");
            return false;
        }

        _profiles.SaveStreamlabsSettings(new StreamlabsSettingsModel
        {
            Host = string.IsNullOrWhiteSpace(Host) ? "127.0.0.1" : Host.Trim(),
            Port = port,
            ApiToken = Token.Trim()
        });
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (Store()) Status = Text("Streamlabs_Saved", "Saved.");
    }

    [RelayCommand]
    private async Task ConnectAsync()
    {
        if (!Store()) return;

        var settings = _profiles.GetStreamlabsSettings();
        Status = Text("Streamlabs_Connecting", "Connecting…");
        await _service.DisconnectAsync();   // an open connection may use the old address
        bool connected = await _service.ConnectAsync(settings.Host, settings.Port, settings.ApiToken);
        Status = connected ? "" : Text("Streamlabs_ConnectFailed", "No answer. Is Streamlabs Desktop running? Another computer also needs the token.");
        RefreshConnection();
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        await _service.DisconnectAsync();
        Status = "";
        RefreshConnection();
    }

    public void Dispose()
    {
        _service.ConnectionStateChanged -= OnConnectionChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
