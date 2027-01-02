using System;
using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Localization;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>An entry of the "screen shows" list of the dial.</summary>
public sealed record DialFaceOption(string Widget, string Name)
{
    public override string ToString() => Name;
}

/// <summary>What the screen of the dial shows: its picture or colour, the time of day, or one live value with a ring (T-11).</summary>
public partial class DialItemViewModel : ILiveValueOwner
{
    private string _displayWidget = DialWidgets.Image;
    private string? _faceText;
    private LiveValueEditor? _liveEditor;

    /// <summary>The user chose something else for the screen, or changed the live value: the canvas draws it and saves.</summary>
    public Action? FaceChangedCallback { get; set; }

    /// <summary>One of <see cref="DialWidgets"/>.</summary>
    public string DisplayWidget
    {
        get => _displayWidget;
        set
        {
            if (!SetField(ref _displayWidget, DialWidgets.Of(value))) return;
            _faceIndex = 0;
            OnPropertyChanged(nameof(SelectedFace));
            OnPropertyChanged(nameof(ShowsLiveValue));
            FaceChangedCallback?.Invoke();
        }
    }

    public IReadOnlyList<DialFaceOption> Faces => new DialFaceOption[]
    {
        new(DialWidgets.Image, LocalizationService.Instance.GetString("Dial_FaceImage", "Picture or colour")),
        new(DialWidgets.Clock, LocalizationService.Instance.GetString("Dial_FaceClock", "Clock")),
        new(DialWidgets.LiveValue, LocalizationService.Instance.GetString("Dial_FaceLive", "Live value"))
    };

    public DialFaceOption SelectedFace
    {
        get => Faces.First(f => f.Widget == _displayWidget);
        set { if (value != null) DisplayWidget = value.Widget; }   // the list says "nothing" for a moment while its names change
    }

    public bool ShowsLiveValue => _displayWidget == DialWidgets.LiveValue;

    /// <summary>The words on the screen now, for the small dial in the window (not saved); null while it shows its picture or colour.</summary>
    public string? FaceText
    {
        get => _faceText;
        set { if (SetField(ref _faceText, value)) OnPropertyChanged(nameof(HasFaceText)); }
    }

    public bool HasFaceText => !string.IsNullOrEmpty(_faceText);

    /// <summary>Always present; only saved while the dial shows a live value.</summary>
    public LiveValueSettings LiveSettings { get; private set; } = new();

    public LiveValueEditor LiveEditor => _liveEditor ??= new LiveValueEditor(this);

    bool ILiveValueOwner.IsDial => true;

    void ILiveValueOwner.OnLiveSettingsChanged()
    {
        _faceIndex = 0;
        FaceChangedCallback?.Invoke();
    }

    public void LoadLiveValue(LiveValueSettings? model)
    {
        LiveSettings = model ?? new LiveValueSettings();
        _liveEditor = null;
        OnPropertyChanged(nameof(LiveSettings));
        OnPropertyChanged(nameof(LiveEditor));
    }

    /// <summary>The settings to save, or <c>null</c> for a dial that shows something else.</summary>
    public LiveValueSettings? ToLiveModel() => ShowsLiveValue ? LiveSettings : null;

    private void NotifyFaceNames()
    {
        OnPropertyChanged(nameof(Faces));
        OnPropertyChanged(nameof(SelectedFace));
        foreach (var face in MoreFaces) face.NotifyNames();
    }
}
