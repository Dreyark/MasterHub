using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Integrations.Spotify;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>The list that "My playlists" loads: the picked one goes into the test field, from where its address can be copied to a key.</summary>
public partial class SettingsPageViewModel
{
    [ObservableProperty]
    private SpotifyPlaylistItem? _selectedSpotifyPlaylist;

    partial void OnSelectedSpotifyPlaylistChanged(SpotifyPlaylistItem? value)
    {
        if (value != null) SpotifyTestUri = value.Uri;
    }
}
