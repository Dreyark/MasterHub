using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>A row of the "during a call" list. An empty id means: do not switch.</summary>
public sealed record CallProfileChoice(string Id, string Name);

/// <summary>The call profile (T-01): which profile the deck shows while a call app records the microphone.</summary>
public partial class ProfilesPageViewModel
{
    public ObservableCollection<CallProfileChoice> CallProfileChoices { get; } = new();

    [ObservableProperty]
    private CallProfileChoice? _selectedCallProfile;

    private bool _fillingCallChoices;

    private void RefreshCallChoices()
    {
        string chosen = _profileService.GetAppSettings().CallProfileId ?? "";

        _fillingCallChoices = true;   // clearing the list resets the selection: that is no pick of the user
        try
        {
            CallProfileChoices.Clear();
            CallProfileChoices.Add(new CallProfileChoice("", LocalizationService.Instance.GetString("Profiles_CallNone", "Do not switch")));
            foreach (var profile in _profileService.GetAllProfiles())
                CallProfileChoices.Add(new CallProfileChoice(profile.Id, profile.Name));

            SelectedCallProfile = CallProfileChoices.FirstOrDefault(c => c.Id == chosen) ?? CallProfileChoices[0];
        }
        finally { _fillingCallChoices = false; }

        if (_smart != null) _smart.CallProfileId = SelectedCallProfile?.Id;
    }

    partial void OnSelectedCallProfileChanged(CallProfileChoice? value)
    {
        if (_fillingCallChoices || value == null) return;

        var settings = _profileService.GetAppSettings();
        if (settings.CallProfileId != value.Id)
        {
            settings.CallProfileId = value.Id;
            _profileService.SaveAppSettings(settings);
        }

        if (_smart != null) _smart.CallProfileId = value.Id;
    }
}
