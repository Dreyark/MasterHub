using System;
using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Settings → Dial (T-19): whether a fader or a knob shows the value it sets on the dial.</summary>
public sealed partial class DialValuesCardViewModel : ObservableObject
{
    private readonly IProfileService _profiles;
    private readonly bool _loading;

    public DialValuesCardViewModel(IProfileService profiles)
    {
        _profiles = profiles ?? throw new ArgumentNullException(nameof(profiles));

        _loading = true;
        ShowValuesOnDial = _profiles.GetAppSettings().ShowValuesOnDial;
        _loading = false;
    }

    [ObservableProperty]
    private bool _showValuesOnDial;

    partial void OnShowValuesOnDialChanged(bool value)
    {
        if (_loading) return;

        // change only this switch: other cards own the rest of the settings
        var settings = _profiles.GetAppSettings();
        if (settings.ShowValuesOnDial == value) return;
        settings.ShowValuesOnDial = value;
        _profiles.SaveAppSettings(settings);
    }
}
