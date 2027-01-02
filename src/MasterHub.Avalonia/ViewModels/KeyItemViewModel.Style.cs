using global::Avalonia.Media;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>The extras of the key's look (T-21): background style, pattern, frame, badge, mirrored picture.</summary>
public partial class KeyItemViewModel
{
    private const string DefaultFrameColor = "#5E81F4";
    private const string DefaultBadgeColor = "#E5484D";

    private KeyStyleModel _style = new();

    /// <summary>What the renderer and the saved profile get; <c>null</c> for a key without extras.</summary>
    public KeyStyleModel? ToStyle() => _style.IsDefault ? null : _style.Clone();

    public void LoadStyle(KeyStyleModel? style)
    {
        _style = style?.Clone() ?? new KeyStyleModel();
        NotifyStyle();
    }

    public bool HasKeyStyle => !_style.IsDefault;

    /// <summary>Position in the list of styles (the order of <see cref="KeyBackgroundStyle"/>).</summary>
    public int BackgroundStyleIndex
    {
        get => (int)_style.Background;
        set
        {
            if (value < 0 || value > (int)KeyBackgroundStyle.Outline || value == (int)_style.Background) return;
            _style.Background = (KeyBackgroundStyle)value;
            StyleChanged();
        }
    }

    /// <summary>Position in the list of patterns (the order of <see cref="KeyPatternKind"/>).</summary>
    public int PatternIndex
    {
        get => (int)_style.Pattern;
        set
        {
            if (value < 0 || value > (int)KeyPatternKind.Checks || value == (int)_style.Pattern) return;
            _style.Pattern = (KeyPatternKind)value;
            StyleChanged();
        }
    }

    public bool HasFrame
    {
        get => _style.FrameColorHex.Length > 0;
        set
        {
            if (value == HasFrame) return;
            _style.FrameColorHex = value ? DefaultFrameColor : "";
            StyleChanged();
        }
    }

    public Color FrameColor
    {
        get => Color.TryParse(_style.FrameColorHex, out var c) ? c : Color.Parse(DefaultFrameColor);
        set
        {
            if (!HasFrame || value == FrameColor) return;
            _style.FrameColorHex = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
            StyleChanged();
        }
    }

    public string BadgeText
    {
        get => _style.BadgeText;
        set
        {
            string badge = KeyStyleModel.Badge(value);
            if (badge == _style.BadgeText) return;
            _style.BadgeText = badge;
            StyleChanged();
        }
    }

    public bool HasBadge => _style.BadgeText.Length > 0;

    public Color BadgeColor
    {
        get => Color.TryParse(_style.BadgeColorHex, out var c) ? c : Color.Parse(DefaultBadgeColor);
        set
        {
            if (value == BadgeColor) return;
            _style.BadgeColorHex = $"#{value.R:X2}{value.G:X2}{value.B:X2}";
            StyleChanged();
        }
    }

    public KeyMotionKind Motion => _style.Motion;

    /// <summary>Position in the list of animations (the order of <see cref="KeyMotionKind"/>).</summary>
    public int MotionIndex
    {
        get => (int)_style.Motion;
        set
        {
            if (value < 0 || value > (int)KeyMotionKind.Glow || value == (int)_style.Motion) return;
            _style.Motion = (KeyMotionKind)value;
            StyleChanged();
        }
    }

    /// <summary>Position in the list of effects (the order of <see cref="KeyEffectKind"/>).</summary>
    public int EffectIndex
    {
        get => (int)_style.Effect;
        set
        {
            if (value < 0 || value > (int)KeyEffectKind.Neon || value == (int)_style.Effect) return;
            _style.Effect = (KeyEffectKind)value;
            StyleChanged();
        }
    }

    public bool MirrorPicture
    {
        get => _style.MirrorPicture;
        set
        {
            if (value == _style.MirrorPicture) return;
            _style.MirrorPicture = value;
            StyleChanged();
        }
    }

    private void StyleChanged()
    {
        NotifyStyle();
        ActionChangedCallback?.Invoke(this);
    }

    private void NotifyStyle()
    {
        OnPropertyChanged(nameof(HasKeyStyle));
        OnPropertyChanged(nameof(BackgroundStyleIndex));
        OnPropertyChanged(nameof(PatternIndex));
        OnPropertyChanged(nameof(HasFrame));
        OnPropertyChanged(nameof(FrameColor));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(HasBadge));
        OnPropertyChanged(nameof(BadgeColor));
        OnPropertyChanged(nameof(MirrorPicture));
        OnPropertyChanged(nameof(MotionIndex));
        OnPropertyChanged(nameof(EffectIndex));
        OnPropertyChanged(nameof(HasNewKeyLook));
    }
}
