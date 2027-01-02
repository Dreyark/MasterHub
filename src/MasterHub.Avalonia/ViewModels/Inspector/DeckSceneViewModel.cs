using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Dialogs;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering.Scenes;

namespace MasterHub.Avalonia.ViewModels.Inspector;

/// <summary>One scene in the list: its picture and name.</summary>
public sealed partial class DeckSceneChoice : ObservableObject
{
    private static readonly Dictionary<DeckSceneKind, Bitmap> s_pictures = new();

    public DeckSceneChoice(DeckSceneKind kind) => Kind = kind;

    public DeckSceneKind Kind { get; }
    public string Name => LocalizationService.Instance.GetString($"Scene_{Kind}", Kind.ToString());

    /// <summary>Drawn when it is first looked at, then kept.</summary>
    public Bitmap Picture
    {
        get
        {
            if (s_pictures.TryGetValue(Kind, out var known)) return known;
            using var png = new MemoryStream(DeckSceneThumbnail.RenderPng(Kind));
            return s_pictures[Kind] = new Bitmap(png);
        }
    }

    [ObservableProperty]
    private bool _isShown;

    internal void Renamed() => OnPropertyChanged(nameof(Name));
}

/// <summary>The living deck (T-23) in the wallpaper tab: which scene moves behind the keys, its colour, speed and amount. It belongs to the page, not to a key.</summary>
public sealed partial class DeckSceneViewModel : ObservableObject
{
    private readonly IProfileService _profiles;
    private readonly IConfirmDialogService _confirm;
    private DeckSceneModel _model = new();

    public DeckSceneViewModel(IProfileService profiles, IConfirmDialogService confirm)
    {
        _profiles = profiles;
        _confirm = confirm;
        ReadPresets();
        LocalizationService.Instance.LanguageChanged += _ => { foreach (var c in Choices) c.Renamed(); };
    }

    public IReadOnlyList<DeckSceneChoice> Choices { get; } = Enum.GetValues<DeckSceneKind>().Select(k => new DeckSceneChoice(k)).ToList();

    /// <summary>A scene was picked or changed.</summary>
    public Action<DeckSceneModel>? Changed { get; set; }

    public Action? TurnedOff { get; set; }

    /// <summary>A scene is shown on this page.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TurnOffCommand))]
    private bool _isOn;

    public DeckSceneModel ToModel() => _model.Clone();

    /// <summary>Takes over what the canvas shows, without telling it back.</summary>
    public void Load(DeckSceneModel? model, bool isOn)
    {
        if (model != null) _model = model.Clone();
        IsOn = isOn;
        Notify();
    }

    [RelayCommand]
    private void Pick(DeckSceneChoice? choice)
    {
        if (choice == null) return;
        if (IsOn && choice.Kind == _model.Kind) return;
        if (choice.Kind != _model.Kind) _model.ColorHex = "";   // the colour was chosen for the other scene
        _model.Kind = choice.Kind;
        Show();
    }

    /// <summary>A scene or a preset was picked.</summary>
    private void Show()
    {
        IsOn = true;
        Notify();
        if (TryFirst || IsTrying) Tried?.Invoke(ToModel());
        else Changed?.Invoke(ToModel());
    }

    [RelayCommand(CanExecute = nameof(IsOn))]
    private void TurnOff()
    {
        IsOn = false;
        Notify();
        TurnedOff?.Invoke();
    }

    public double Speed
    {
        get => DeckSceneModel.Percent(_model.Speed);
        set => Set(_model.Speed, DeckSceneModel.Percent((int)value), v => _model.Speed = v);
    }

    public double Density
    {
        get => DeckSceneModel.Percent(_model.Density);
        set => Set(_model.Density, DeckSceneModel.Percent((int)value), v => _model.Density = v);
    }

    public string SpeedLabel => $"{Speed:0}%";
    public string DensityLabel => $"{Density:0}%";

    public Color Color
    {
        get
        {
            var c = DeckScene.ColorOf(_model);
            return Color.FromRgb(c.Red, c.Green, c.Blue);
        }
        set
        {
            if (value.R == Color.R && value.G == Color.G && value.B == Color.B) return;   // the picker echoes what it was given
            Set(_model.ColorHex, $"#{value.R:X2}{value.G:X2}{value.B:X2}", v => _model.ColorHex = v);
        }
    }

    public bool HasOwnColor => _model.ColorHex.Length > 0;

    [RelayCommand]
    private void ResetColor() => Set(_model.ColorHex, "", v => _model.ColorHex = v);

    public bool Ripples
    {
        get => _model.Ripples;
        set => Set(_model.Ripples, value, v => _model.Ripples = v);
    }

    public bool LightsFollow
    {
        get => _model.LightsFollow;
        set => Set(_model.LightsFollow, value, v => _model.LightsFollow = v);
    }

    public bool FollowsLoad
    {
        get => _model.FollowsLoad;
        set => Set(_model.FollowsLoad, value, v => _model.FollowsLoad = v);
    }

    public bool FollowsCover
    {
        get => _model.FollowsCover;
        set => Set(_model.FollowsCover, value, v => _model.FollowsCover = v);
    }

    private void Set<T>(T old, T value, Action<T> store)
    {
        if (EqualityComparer<T>.Default.Equals(old, value)) return;
        store(value);
        Notify();
        if (!IsOn) return;
        if (IsTrying) Tried?.Invoke(ToModel());
        else Changed?.Invoke(ToModel());
    }

    private void Notify()
    {
        foreach (var choice in Choices) choice.IsShown = IsOn && choice.Kind == _model.Kind;
        OnPropertyChanged(nameof(Speed));
        OnPropertyChanged(nameof(SpeedLabel));
        OnPropertyChanged(nameof(Density));
        OnPropertyChanged(nameof(DensityLabel));
        OnPropertyChanged(nameof(Color));
        OnPropertyChanged(nameof(HasOwnColor));
        OnPropertyChanged(nameof(Ripples));
        OnPropertyChanged(nameof(LightsFollow));
        OnPropertyChanged(nameof(FollowsLoad));
        OnPropertyChanged(nameof(FollowsCover));
    }
}
