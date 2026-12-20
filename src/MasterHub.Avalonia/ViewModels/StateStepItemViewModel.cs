using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;
using MasterHub.Core.Rendering;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>Edits one state of a multi-state key (the inspector cards bind to it).</summary>
public sealed class StateStepItemViewModel : ObservableObject
{
    private static readonly Regex Hex = new("^#[0-9a-fA-F]{6}$");
    private readonly Action _changed;
    private Color _background, _textColor;
    private bool _isCurrent;

    public StateStepItemViewModel(KeyStateStep step, int number, Action changed)
    {
        Step = step;
        Number = number;
        _changed = changed;
        _background = FromHex(step.BackgroundColorHex, Color.Parse("#2E7D32"));   // what the picker starts at
        _textColor = FromHex(step.TextColorHex, Color.Parse("#FFFFFF"));
    }

    public KeyStateStep Step { get; }
    public int Number { get; }
    public string Header => string.Format(LocalizationService.Instance.GetString("States_Number", "State {0}"), Number);
    public bool CanMoveUp => Number > 1;

    /// <summary>The state the key shows now.</summary>
    public bool IsCurrent { get => _isCurrent; set => SetProperty(ref _isCurrent, value); }

    public DeckActionType Action => Step.Action;
    public bool HasAction => Step.Action != DeckActionType.None;
    public bool ShowsParameter => KeyItemViewModel.NeedsParameter(Step.Action) || Step.Action == DeckActionType.AudioOutputSwitch;

    public string ActionName =>
        KeyItemViewModel.GestureActionOptions.FirstOrDefault(o => o.Action == Step.Action)?.Name ??
        (HasAction ? Step.Action.ToString() : LocalizationService.Instance.GetString("Gesture_NoAction", "— none —"));

    public void SetAction(DeckActionType action, string parameter)
    {
        Step.Action = action;
        Step.Parameter = parameter;
        OnPropertyChanged(string.Empty);
        _changed();
    }

    // a TextBox writes back what it was given when its card is built: only a real change is saved
    public string Parameter { get => Step.Parameter; set => Set(Step.Parameter, value, v => Step.Parameter = v); }
    public string Title { get => Step.Title; set => Set(Step.Title, value, v => Step.Title = v); }
    public string Subtitle { get => Step.Subtitle; set => Set(Step.Subtitle, value, v => Step.Subtitle = v); }

    public bool UseBackground
    {
        get => Step.BackgroundColorHex.Length > 0;
        set { if (value != UseBackground) Apply(() => Step.BackgroundColorHex = value ? LookRuleItemViewModel.ToHex(_background) : ""); }
    }

    public Color BackgroundColor
    {
        get => _background;
        set { if (value != _background) Apply(() => { _background = value; if (UseBackground) Step.BackgroundColorHex = LookRuleItemViewModel.ToHex(value); }); }
    }

    public bool UseTextColor
    {
        get => Step.TextColorHex.Length > 0;
        set { if (value != UseTextColor) Apply(() => Step.TextColorHex = value ? LookRuleItemViewModel.ToHex(_textColor) : ""); }
    }

    public Color TextColor
    {
        get => _textColor;
        set { if (value != _textColor) Apply(() => { _textColor = value; if (UseTextColor) Step.TextColorHex = LookRuleItemViewModel.ToHex(value); }); }
    }

    private Bitmap? _picture;
    private string _picturePath = "", _pictureError = "";

    public bool HasPicture => Step.ImagePath != null;
    public string PictureError { get => _pictureError; private set => SetProperty(ref _pictureError, value); }

    /// <summary>A small copy of the picture for the card; null when there is none or the file cannot be read.</summary>
    public Bitmap? Picture
    {
        get
        {
            string path = Step.ImagePath ?? "";
            if (path == _picturePath) return _picture;

            _picturePath = path;
            _picture = null;
            try
            {
                if (File.Exists(path))
                {
                    using var file = File.OpenRead(path);
                    _picture = Bitmap.DecodeToWidth(file, 56);
                }
            }
            catch (Exception ex) { AppLog.Ignored(ex); }
            return _picture;
        }
    }

    /// <summary>Takes a picked file (checked and copied like a key picture); null removes the picture.</summary>
    public void SetPicture(string? path)
    {
        PictureError = "";
        if (!string.IsNullOrWhiteSpace(path))
        {
            var check = MediaValidationService.Instance.Validate(path);
            if (!check.IsValid)
            {
                string key = check.ErrorKey ?? "Media_Error_CorruptOrUnsupported";
                string template = LocalizationService.Instance.GetString(key, key);
                PictureError = check.ErrorArgs is { Length: > 0 } args ? string.Format(template, args) : template;
                return;
            }
            path = Services.MediaPaths.ToStore(path);
        }
        Apply(() => Step.ImagePath = path);
    }

    private void Set(string current, string? value, Action<string> write)
    {
        if ((value ?? "") != current) Apply(() => write(value ?? ""));
    }

    private void Apply(Action change)
    {
        change();
        OnPropertyChanged(string.Empty);
        _changed();
    }

    private static Color FromHex(string hex, Color fallback) => Hex.IsMatch(hex.Trim()) && Color.TryParse(hex.Trim(), out var c) ? c : fallback;
}
