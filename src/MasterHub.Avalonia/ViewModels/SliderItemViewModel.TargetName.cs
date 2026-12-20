using MasterHub.Core.Audio;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>Targets that need a name besides their kind: a light of Home Assistant, a source in the mixer of OBS or Streamlabs.</summary>
public partial class SliderItemViewModel
{
    public bool NeedsTargetName => _targetType is AudioTargetType.HomeAssistantLight or AudioTargetType.ObsSource or AudioTargetType.StreamlabsSource;

    public string TargetName
    {
        get => _targetProcessName;
        set
        {
            if (!NeedsTargetName || value == null || value == _targetProcessName) return;
            SetTarget(_targetType, value, NamedTargetTitle(value));
        }
    }

    public string TargetNameLabel => LocalizationService.Instance.GetString(
        _targetType == AudioTargetType.HomeAssistantLight ? "Slider_LightName" : "Slider_SourceName");

    public string TargetNameHint => LocalizationService.Instance.GetString(
        _targetType == AudioTargetType.HomeAssistantLight ? "Slider_LightNameHint" : "Slider_SourceNameHint");

    /// <summary>What the fader says it controls; without a name, the kind alone.</summary>
    private string NamedTargetTitle(string name)
    {
        var loc = LocalizationService.Instance;
        bool unnamed = string.IsNullOrWhiteSpace(name);
        return _targetType switch
        {
            AudioTargetType.ObsSource => unnamed ? loc.GetString("Fader_ObsSource") : "OBS: " + name.Trim(),
            AudioTargetType.StreamlabsSource => unnamed ? loc.GetString("Fader_StreamlabsSource") : "Streamlabs: " + name.Trim(),
            _ => unnamed ? loc.GetString("Roller_HomeAssistantLightBrightness") : "💡 " + name.Trim()
        };
    }

    private void NotifyTargetName()
    {
        OnPropertyChanged(nameof(NeedsTargetName));
        OnPropertyChanged(nameof(TargetName));
        OnPropertyChanged(nameof(TargetNameLabel));
        OnPropertyChanged(nameof(TargetNameHint));
    }
}
