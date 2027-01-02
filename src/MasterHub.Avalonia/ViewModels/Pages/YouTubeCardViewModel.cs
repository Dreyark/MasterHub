using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Settings → YouTube: the channel meant when a key names none, and an API key for those who have one.</summary>
public sealed partial class YouTubeCardViewModel : ObservableObject
{
    private readonly IYouTubeService _service;
    private readonly IProfileService _profiles;

    public YouTubeCardViewModel(IYouTubeService service, IProfileService profiles)
    {
        _service = service;
        _profiles = profiles;

        var settings = profiles.GetYouTubeSettings();
        _channel = settings.Channel;
        _apiKey = settings.ApiKey;
    }

    [ObservableProperty]
    private string _channel;

    [ObservableProperty]
    private string _apiKey;

    [ObservableProperty]
    private string _status = "";

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    private void Store()
    {
        var settings = new YouTubeSettingsModel { Channel = (Channel ?? "").Trim(), ApiKey = (ApiKey ?? "").Trim() };
        _profiles.SaveYouTubeSettings(settings);
        _service.Configure(settings.Channel, settings.ApiKey);
    }

    [RelayCommand]
    private void Save()
    {
        Store();
        Status = Text("Streamlabs_Saved", "Saved.");
    }

    /// <summary>Saves, asks YouTube once and says what it answered: the quickest way to see whether the channel and the key are right.</summary>
    [RelayCommand]
    private async Task CheckAsync()
    {
        Store();
        Status = Text("YouTube_Checking", "Asking YouTube…");
        var answer = await _service.FetchStreamStatusAsync();
        string name = string.IsNullOrWhiteSpace(answer.ChannelTitle) ? Channel.Trim() : answer.ChannelTitle;
        Status = answer switch
        {
            { Success: false } => answer.ErrorMessage ?? "",
            { IsLive: false } => string.Format(Text("YouTube_NotLive", "{0} is not live now."), name),
            { ViewersKnown: false } => string.Format(Text("YouTube_LiveHidden", "{0} is live; the number of viewers is hidden."), name),
            _ => string.Format(Text("YouTube_LiveNow", "{0} is live. Watching now: {1}"), name, answer.ConcurrentViewers)
        };
    }
}
