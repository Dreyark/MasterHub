using System.Collections.Generic;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using global::Avalonia.Media;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;
using SkiaSharp;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>Where the look for new keys is kept (the active profile).</summary>
public interface INewKeyLookStore
{
    NewKeyLookModel? NewKeyLook { get; set; }
}

/// <summary>The look new keys start with, and the warning about text that cannot be read (T-21 f).</summary>
public partial class KeyItemViewModel
{
    public INewKeyLookStore? NewKeyLooks { get; set; }

    public bool HasNewKeyLook => NewKeyLooks?.NewKeyLook != null;

    /// <summary>Nothing on the key and no look chosen for it yet: it may take the profile's one.</summary>
    public bool IsUntouched => AssignedAction == DeckActionType.None && string.IsNullOrWhiteSpace(ImagePath) && !HasKeyStyle &&
                               _backgroundColorHex is "" or "#000000" && _textColorHex is "" or "#FFFFFF";

    [RelayCommand]
    private void UseLookForNewKeys()
    {
        if (NewKeyLooks == null) return;
        NewKeyLooks.NewKeyLook = new NewKeyLookModel
        {
            BackgroundColorHex = BackgroundColorHex,
            TextColorHex = TextColorHex,
            SubtitleColorHex = SubtitleColorHex,
            Background = _style.Background,
            Pattern = _style.Pattern,
            Effect = _style.Effect,
            FrameColorHex = _style.FrameColorHex,
            TitleFontFamily = TitleFontFamily,
            TitleFontSize = TitleFontSize,
            TitleIsBold = TitleIsBold,
            TitleIsItalic = TitleIsItalic,
            SubtitleFontFamily = SubtitleFontFamily,
            SubtitleFontSize = SubtitleFontSize,
            SubtitleIsBold = SubtitleIsBold,
            SubtitleIsItalic = SubtitleIsItalic
        };
        OnPropertyChanged(nameof(HasNewKeyLook));
    }

    [RelayCommand]
    private void ForgetNewKeyLook()
    {
        if (NewKeyLooks == null) return;
        NewKeyLooks.NewKeyLook = null;
        OnPropertyChanged(nameof(HasNewKeyLook));
    }

    /// <summary>Gives a new key the profile's look; the change is reported once, not once per field.</summary>
    public void ApplyNewKeyLook()
    {
        if (NewKeyLooks?.NewKeyLook is not { } look) return;

        var changed = ActionChangedCallback;
        ActionChangedCallback = null;
        try
        {
            BackgroundColorHex = look.BackgroundColorHex;
            TextColorHex = look.TextColorHex;
            SubtitleColorHex = look.SubtitleColorHex;
            LoadStyle(new KeyStyleModel { Background = look.Background, Pattern = look.Pattern, Effect = look.Effect, FrameColorHex = look.FrameColorHex ?? "" });
            if (!string.IsNullOrWhiteSpace(look.TitleFontFamily)) TitleFontFamily = look.TitleFontFamily;
            TitleFontSize = look.TitleFontSize;
            TitleIsBold = look.TitleIsBold;
            TitleIsItalic = look.TitleIsItalic;
            if (!string.IsNullOrWhiteSpace(look.SubtitleFontFamily)) SubtitleFontFamily = look.SubtitleFontFamily;
            SubtitleFontSize = look.SubtitleFontSize;
            SubtitleIsBold = look.SubtitleIsBold;
            SubtitleIsItalic = look.SubtitleIsItalic;
        }
        finally
        {
            ActionChangedCallback = changed;
        }
        changed?.Invoke(this);
    }

    /// <summary>The title or the subtitle of the state being edited is hard to tell from the key's colour. A picture is not judged.</summary>
    public bool HasLowContrast
    {
        get
        {
            if (AssignedAction == DeckActionType.None || HasCurrentEditImage) return false;
            // an outlined key is black inside its ring, whatever its colour
            var background = _style.Background == KeyBackgroundStyle.Outline ? SKColors.Black : ToSkia(CurrentEditBgColor);
            return (DisplayTitle.Length > 0 && Hard(CurrentEditTitleColor, background)) ||
                   (HasSubtitle && Hard(CurrentEditSubtitleColor, background));
        }
    }

    private static bool Hard(Color text, SKColor background) => ColorContrast.Ratio(ToSkia(text), background) < ColorContrast.ReadableOnAKey;

    private static SKColor ToSkia(Color c) => new(c.R, c.G, c.B);

    private static readonly HashSet<string> ContrastInputs = new()
    {
        nameof(AssignedAction), nameof(BackgroundColor), nameof(ActiveBackgroundColor), nameof(TitleColor), nameof(SubtitleColorHex),
        nameof(ActiveTitleColor), nameof(ActiveSubtitleColor), nameof(CurrentEditBgColor), nameof(CurrentEditTitleColor),
        nameof(CurrentEditSubtitleColor), nameof(BackgroundStyleIndex), nameof(HasCurrentEditImage), nameof(HasAnyImage),
        nameof(DisplayTitle), nameof(DisplaySubtitle)
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != null && ContrastInputs.Contains(e.PropertyName))
        {
            base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(HasLowContrast)));
        }
    }
}
