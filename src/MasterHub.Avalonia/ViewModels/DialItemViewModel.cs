using System;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels;

public partial class DialItemViewModel : ObservableObject, IDisposable
{
    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        return SetProperty(ref field, value, propertyName);
    }

    private int _steps;
    private string _lastDirection = "—";
    private bool _isSelected;
    private bool _isActivityActive;
    private bool _isPressed;
    private RollerActionType _rotateAction = RollerActionType.MasterVolume;
    private DeckActionType _pressAction = DeckActionType.MasterMute;
    private string _pressActionParameter = "";
    private byte _brightness = 100;
    private string _colorHex = "#00E5A3";
    private string? _imagePath;
    private string _displayWidget = "Image";
    private readonly Action<string> _onLanguageChanged;

    public string Name => LocalizationService.Instance.GetString("Dial_Title", "Pokrętło Dial IPS");
    public string LastDirectionDisplay => string.Format(LocalizationService.Instance.GetString("Roller_LastDirection", "Ostatni ruch: {0}"), LastDirection);

    public Action<DialItemViewModel>? ActionChangedCallback { get; set; }
    public Action<DialItemViewModel, byte>? BrightnessChangedCallback { get; set; }
    public Action<DialItemViewModel, string?>? ImageChangedCallback { get; set; }
    public Action<DialItemViewModel, string>? ColorChangedCallback { get; set; }

    /// <summary>T-05: hold and double-press of the dial click, next to the tap (<see cref="PressAction"/>).</summary>
    public ControlGestures Gestures { get; } = new();

    /// <summary>T-12: "When" rules of the dial.</summary>
    public ControlLooks Looks { get; } = new(() => LocalizationService.Instance.GetString("ControlLook_DialHint", "While a condition holds the dial shows this colour."));

    /// <summary>The rules changed: the canvas shows the dial as it should be now and refreshes what the rules need.</summary>
    public Action<DialItemViewModel>? LooksChangedCallback { get; set; }

    public DialItemViewModel()
    {
        _onLanguageChanged = _ => NotifyLanguageChanged();
        Gestures.Changed = () => ActionChangedCallback?.Invoke(this);
        Looks.Changed = () => LooksChangedCallback?.Invoke(this);
        LocalizationService.Instance.LanguageChanged += _onLanguageChanged;
    }

    public void Dispose()
    {
        LocalizationService.Instance.LanguageChanged -= _onLanguageChanged;
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public bool IsPressed
    {
        get => _isPressed;
        set => SetField(ref _isPressed, value);
    }

    public int Steps
    {
        get => _steps;
        set
        {
            if (SetField(ref _steps, value))
            {
                OnPropertyChanged(nameof(StepsDisplay));
            }
        }
    }

    public string StepsDisplay => $"{Steps}";

    public string LastDirection
    {
        get => _lastDirection;
        set
        {
            if (SetField(ref _lastDirection, value))
            {
                OnPropertyChanged(nameof(LastDirectionDisplay));
            }
        }
    }

    public bool IsActivityActive
    {
        get => _isActivityActive;
        set => SetField(ref _isActivityActive, value);
    }

    private string _rotateModes = "";

    /// <summary>T-17 i: the turn jobs when RotateAction is Modes ("MasterVolume, ScrollVertical, MediaTrack").</summary>
    public string RotateModes
    {
        get => _rotateModes;
        set
        {
            if (SetField(ref _rotateModes, value ?? ""))
            {
                ModeIndex = 0;
                ActionChangedCallback?.Invoke(this);
            }
        }
    }

    /// <summary>T-17 i: the inspector shows the modes field only for a "Modes" control.</summary>
    public bool IsModesAction => RotateAction == RollerActionType.Modes;

    /// <summary>The mode in use (not saved: a restart begins with the first mode).</summary>
    public int ModeIndex { get; set; }

    public RollerActionType RotateAction
    {
        get => _rotateAction;
        set
        {
            if (SetField(ref _rotateAction, value))
            {
                OnPropertyChanged(nameof(RotateActionDisplayName));
                OnPropertyChanged(nameof(HasAction));
                OnPropertyChanged(nameof(IsModesAction));
                ActionChangedCallback?.Invoke(this);
            }
        }
    }

    public DeckActionType PressAction
    {
        get => _pressAction;
        set
        {
            if (SetField(ref _pressAction, value))
            {
                OnPropertyChanged(nameof(PressActionDisplayName));
                OnPropertyChanged(nameof(HasAction));
                ActionChangedCallback?.Invoke(this);
            }
        }
    }

    public string PressActionParameter
    {
        get => _pressActionParameter;
        set
        {
            if (SetField(ref _pressActionParameter, value))
            {
                ActionChangedCallback?.Invoke(this);
            }
        }
    }

    public byte Brightness
    {
        get => _brightness;
        set
        {
            if (SetField(ref _brightness, value))
            {
                OnPropertyChanged(nameof(BrightnessDisplay));
                BrightnessChangedCallback?.Invoke(this, value);
            }
        }
    }

    public string BrightnessDisplay => $"{Brightness}%";

    public string ColorHex
    {
        get => _colorHex;
        set
        {
            if (SetField(ref _colorHex, value))
            {
                OnPropertyChanged(nameof(Color));
                OnPropertyChanged(nameof(ColorBrush));
                ColorChangedCallback?.Invoke(this, value);
            }
        }
    }

    public Color Color
    {
        get => Color.TryParse(_colorHex, out var c) ? c : Color.FromRgb(0x00, 0xE5, 0xA3);
        set => ColorHex = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
    }

    public static System.Collections.Generic.IReadOnlyList<MasterHub.Core.Rendering.ColorStudioHelper.ColorItem> PresetColors =>
        MasterHub.Core.Rendering.ColorStudioHelper.CuratedPalette;

    public void SelectColor(string hex)
    {
        ColorHex = hex;
        if (Brightness == 0 && hex != "#000000")
        {
            Brightness = 100;
        }
    }

    public IBrush ColorBrush
    {
        get
        {
            try
            {
                if (Color.TryParse(_colorHex, out var c))
                {
                    return new SolidColorBrush(c);
                }
            }
            catch { }
            return new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xA3));
        }
    }

    public string? ImagePath
    {
        get => _imagePath;
        set
        {
            if (SetField(ref _imagePath, value))
            {
                OnPropertyChanged(nameof(HasCustomImage));
                ImageChangedCallback?.Invoke(this, value);
            }
        }
    }

    public bool HasCustomImage => !string.IsNullOrWhiteSpace(_imagePath);

    public string DisplayWidget
    {
        get => _displayWidget;
        set => SetField(ref _displayWidget, value);
    }

    public bool HasAction => _rotateAction != RollerActionType.None || _pressAction != DeckActionType.None;

    public string RotateActionDisplayName
    {
        get
        {
            var loc = LocalizationService.Instance;
            return RotateAction switch
            {
                RollerActionType.None => loc.GetString("Action_None"),
                RollerActionType.MasterVolume => loc.GetString("Roller_Volume"),
                RollerActionType.ScrollVertical => loc.GetString("Roller_ScrollV"),
                RollerActionType.ScrollHorizontal => loc.GetString("Roller_ScrollH"),
                RollerActionType.MediaTrack => loc.GetString("Roller_Media"),
                RollerActionType.RazerDpiCycle => loc.GetString("Roller_RazerDpi"),
                RollerActionType.RazerProfileCycle => loc.GetString("Roller_RazerProfiles"),
                RollerActionType.RazerPollingRateCycle => loc.GetString("Roller_RazerPolling"),
                RollerActionType.WootingProfileCycle => loc.GetString("Roller_WootingProfiles"),
                RollerActionType.DeckBrightness => loc.GetString("Roller_DeckBrightness", "Deck brightness"),
                RollerActionType.ForegroundAppVolume => loc.GetString("Roller_ForegroundApp", "Volume of the program on top"),
                RollerActionType.MediaSeek => loc.GetString("Roller_MediaSeek", "Seek (player on top)"),
                RollerActionType.Modes => loc.GetString("Roller_Modes", "Modes (press switches)"),
                RollerActionType.TimerMinutes => loc.GetString("Roller_TimerMinutes", "Timer minutes"),
                RollerActionType.HomeAssistantLightBrightness => loc.GetString("Roller_HomeAssistantLightBrightness"),
                _ => RotateAction.ToString()
            };
        }
    }

    public string PressActionDisplayName
    {
        get
        {
            var loc = LocalizationService.Instance;
            return PressAction switch
            {
                DeckActionType.None => loc.GetString("Action_None"),
                DeckActionType.MasterMute => loc.GetString("Action_MasterMute", "Wycisz / Odcisz Głośniki"),
                DeckActionType.MicMute => loc.GetString("Action_MicMute", "Wycisz / Odcisz Mikrofon"),
                DeckActionType.MediaPlayPause => loc.GetString("Action_MediaPlayPause", "Play / Pause"),
                DeckActionType.MediaNext => loc.GetString("Action_MediaNext", "Następny utwór"),
                DeckActionType.MediaPrevious => loc.GetString("Action_MediaPrevious", "Poprzedni utwór"),
                _ => PressAction.ToString()
            };
        }
    }

    [RelayCommand]
    public void ClearAction()
    {
        RotateAction = RollerActionType.None;
        PressAction = DeckActionType.None;
        ImagePath = null;
    }

    public void ResetSteps()
    {
        Steps = 0;
        LastDirection = "—";
    }

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(RotateActionDisplayName));
        OnPropertyChanged(nameof(PressActionDisplayName));
        OnPropertyChanged(nameof(LastDirectionDisplay));
    }
}
