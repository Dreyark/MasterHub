using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>One of the screens behind the first one of the dial (T-19).</summary>
public sealed partial class DialFaceItem : ObservableObject, ILiveValueOwner
{
    private readonly DialItemViewModel _dial;
    private string _widget;
    private LiveValueEditor? _editor;

    public DialFaceItem(DialItemViewModel dial, DialFaceModel model)
    {
        _dial = dial;
        _widget = DialWidgets.Of(model.Widget);
        LiveSettings = model.LiveValue ?? new LiveValueSettings();
    }

    public LiveValueSettings LiveSettings { get; }

    public LiveValueEditor LiveEditor => _editor ??= new LiveValueEditor(this);

    bool ILiveValueOwner.IsDial => true;

    void ILiveValueOwner.OnLiveSettingsChanged() => _dial.OnMoreFacesChanged(this);

    public string Widget => _widget;

    public bool ShowsLiveValue => _widget == DialWidgets.LiveValue;

    public IReadOnlyList<DialFaceOption> Kinds => _dial.Faces;

    public DialFaceOption SelectedKind
    {
        get => Kinds.First(k => k.Widget == _widget);
        set
        {
            if (value == null || value.Widget == _widget) return;   // the list says "nothing" for a moment while its names change
            _widget = value.Widget;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowsLiveValue));
            _dial.OnMoreFacesChanged(this);
        }
    }

    [RelayCommand]
    private void Remove() => _dial.RemoveFace(this);

    internal void NotifyNames()
    {
        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(SelectedKind));
    }

    internal DialFaceModel ToModel() => new() { Widget = _widget, LiveValue = ShowsLiveValue ? LiveSettings : null };
}

/// <summary>The screens of the dial that a turn goes through (T-19): the first one, then those of <see cref="MoreFaces"/>, and round again.</summary>
public partial class DialItemViewModel
{
    private int _faceIndex;   // 0 = the first screen; not saved, a profile starts with its first one

    public ObservableCollection<DialFaceItem> MoreFaces { get; } = new();

    public bool HasMoreFaces => MoreFaces.Count > 0;

    public bool CanAddFace => MoreFaces.Count < DialAssignmentModel.MaxMoreFaces;

    /// <summary>There are screens, but the dial does something else when it is turned.</summary>
    public bool NeedsTurnJob => HasMoreFaces && RotateAction != RollerActionType.DialFaces &&
        !(IsModesAction && RollerModes.Parse(RotateModes).Contains(RollerActionType.DialFaces));

    private DialFaceItem? ShownFace => _faceIndex > 0 && _faceIndex <= MoreFaces.Count ? MoreFaces[_faceIndex - 1] : null;

    /// <summary>What stands on the screen now, one of <see cref="DialWidgets"/>.</summary>
    public string ShownWidget => ShownFace?.Widget ?? DisplayWidget;

    /// <summary>The source of the value that stands on the screen now.</summary>
    public LiveValueSettings ShownLiveSettings => ShownFace?.LiveSettings ?? LiveSettings;

    /// <summary>One screen on or back; false when there is only one.</summary>
    public bool TurnFace(int direction)
    {
        if (!HasMoreFaces || direction == 0) return false;
        int count = MoreFaces.Count + 1;
        _faceIndex = (_faceIndex + Math.Sign(direction) + count) % count;   // one screen a step, also when the dial is turned fast
        return true;
    }

    [RelayCommand]
    private void AddFace()
    {
        if (!CanAddFace) return;
        var face = new DialFaceItem(this, new DialFaceModel { Widget = ShownWidget == DialWidgets.Clock ? DialWidgets.LiveValue : DialWidgets.Clock });
        MoreFaces.Add(face);
        if (RotateAction == RollerActionType.None) RotateAction = RollerActionType.DialFaces;   // a screen that nothing turns to would never be seen
        OnMoreFacesChanged(face);
    }

    [RelayCommand]
    private void TurnThroughFaces() => RotateAction = RollerActionType.DialFaces;

    internal void RemoveFace(DialFaceItem face)
    {
        if (!MoreFaces.Remove(face)) return;
        OnMoreFacesChanged(null);
    }

    /// <summary>The dial shows the screen that is being edited, so that the change can be seen.</summary>
    internal void OnMoreFacesChanged(DialFaceItem? edited)
    {
        _faceIndex = edited == null ? 0 : MoreFaces.IndexOf(edited) + 1;
        NotifyMoreFaces();
        FaceChangedCallback?.Invoke();
    }

    public void LoadMoreFaces(IEnumerable<DialFaceModel>? models)
    {
        _faceIndex = 0;
        MoreFaces.Clear();
        foreach (var model in (models ?? []).Where(m => m != null).Take(DialAssignmentModel.MaxMoreFaces)) MoreFaces.Add(new DialFaceItem(this, model));
        NotifyMoreFaces();
    }

    public List<DialFaceModel>? ToMoreFaces() => HasMoreFaces ? MoreFaces.Select(f => f.ToModel()).ToList() : null;

    private void NotifyMoreFaces()
    {
        OnPropertyChanged(nameof(HasMoreFaces));
        OnPropertyChanged(nameof(CanAddFace));
        OnPropertyChanged(nameof(NeedsTurnJob));
    }
}
