using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Inspector;

/// <summary>The user's own scenes, and the 20 seconds a scene can be tried out for.</summary>
public sealed partial class DeckSceneViewModel
{
    public ObservableCollection<ScenePreset> Presets { get; } = new();

    public bool HasPresets => Presets.Count > 0;
    public int MaxPresetName => ScenePreset.MaxNameLength;

    /// <summary>The name for the scene that is shown.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SavePresetCommand))]
    private string _presetName = "";

    private bool CanSavePreset =>
        !string.IsNullOrWhiteSpace(PresetName) && (Presets.Count < ScenePreset.MaxCount || Presets.Any(p => ScenePreset.IsNamed(p, PresetName)));

    [RelayCommand(CanExecute = nameof(CanSavePreset))]
    private void SavePreset()
    {
        if (!_profiles.SaveScenePreset(PresetName, _model)) return;
        PresetName = "";
        ReadPresets();
    }

    [RelayCommand]
    private void UsePreset(ScenePreset? preset)
    {
        if (preset == null) return;
        _model = preset.Scene.Clone();
        Show();
    }

    [RelayCommand]
    private async Task RemovePreset(ScenePreset? preset)
    {
        if (preset == null || !await _confirm.ConfirmAsync(ConfirmRequests.DeleteScenePreset(preset.Name))) return;
        _profiles.RemoveScenePreset(preset.Name);
        ReadPresets();
    }

    private void ReadPresets()
    {
        Presets.Clear();
        foreach (var preset in _profiles.GetScenePresets()) Presets.Add(preset);
        OnPropertyChanged(nameof(HasPresets));
        SavePresetCommand.NotifyCanExecuteChanged();
    }

    // ── trying out ──────────────────────────────────────────────────────────────────────────

    /// <summary>A scene that is picked is only tried out first.</summary>
    [ObservableProperty]
    private bool _tryFirst;

    [ObservableProperty]
    private bool _isTrying;

    [ObservableProperty]
    private string _trialText = "";

    /// <summary>Show a scene without saving it.</summary>
    public Action<DeckSceneModel>? Tried { get; set; }
    public Action? Kept { get; set; }
    public Action? PutBack { get; set; }

    /// <summary>From the canvas: this many seconds are left; 0 = the trial is over.</summary>
    internal void ShowTrial(int secondsLeft)
    {
        IsTrying = secondsLeft > 0;
        TrialText = IsTrying ? string.Format(LocalizationService.Instance.GetString("Draft_SecondsLeft", "{0} s left"), secondsLeft) : "";
    }

    [RelayCommand]
    private void Keep() => Kept?.Invoke();

    [RelayCommand]
    private void Return() => PutBack?.Invoke();
}
