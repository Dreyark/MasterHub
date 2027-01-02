using System;
using System.Collections.Generic;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// The look of all selected keys at once (T-21 e). It shows the values of the first key; only what is changed here is put on the
/// keys, the rest of each key stays as it is.
/// </summary>
public sealed partial class MultiKeyEditViewModel : ObservableObject
{
    private readonly CanvasViewModel _canvas;
    private readonly Dictionary<string, Action<KeyItemViewModel>> _pending = new();

    public MultiKeyEditViewModel(CanvasViewModel canvas) => _canvas = canvas;

    /// <summary>The pickers have no alpha: a see-through colour given to one would come back changed, as if it had been picked.</summary>
    private static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);

    private KeyItemViewModel? First => _canvas.SelectedKey;

    public string Title => string.Format(LocalizationService.Instance.GetString("MultiKey_Title", "Selected keys: {0}"), _canvas.SelectedKeys.Count);

    public string SpreadText => string.Format(LocalizationService.Instance.GetString("MultiKey_Spread", "Give all the look of key {0}"), First?.Number ?? 0);

    public Color Background
    {
        get => Opaque(First?.BackgroundColor ?? Colors.Black);
        set => Change(nameof(Background), value == Background, k => k.BackgroundColor = value);
    }

    public Color TextColor
    {
        get => Opaque(First?.TitleColor ?? Colors.White);
        set => Change(nameof(TextColor), value == TextColor, k => k.TitleColor = value);
    }

    public int BackgroundStyleIndex
    {
        get => First?.BackgroundStyleIndex ?? 0;
        set { if (value >= 0) Change(nameof(BackgroundStyleIndex), value == BackgroundStyleIndex, k => k.BackgroundStyleIndex = value); }
    }

    public int PatternIndex
    {
        get => First?.PatternIndex ?? 0;
        set { if (value >= 0) Change(nameof(PatternIndex), value == PatternIndex, k => k.PatternIndex = value); }
    }

    public int EffectIndex
    {
        get => First?.EffectIndex ?? 0;
        set { if (value >= 0) Change(nameof(EffectIndex), value == EffectIndex, k => k.EffectIndex = value); }
    }

    public bool HasFrame
    {
        get => First?.HasFrame ?? false;
        set => Change(nameof(HasFrame), value == HasFrame, k => k.HasFrame = value);
    }

    public Color FrameColor
    {
        get => Opaque(First?.FrameColor ?? Colors.Black);
        set { if (HasFrame) Change(nameof(FrameColor), value == FrameColor, k => { k.HasFrame = true; k.FrameColor = value; }); }
    }

    [RelayCommand]
    private void SpreadLook()
    {
        Flush();
        _canvas.SpreadLook();
    }

    [RelayCommand]
    private void Clear() => _canvas.ClearKey();

    /// <summary>Drawing 15 keys for every step of a drag would lag behind the pointer: only the newest value of each field is applied.</summary>
    private void Change(string property, bool asShown, Action<KeyItemViewModel> change)
    {
        if (!_canvas.IsMultiSelection) return;
        if (asShown && !_pending.ContainsKey(property)) return;   // a control only echoed what it was given
        if (_pending.Count == 0) Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
        _pending[property] = change;
    }

    /// <summary>Applies what waits; also called before the selection changes, so it lands on the keys it was meant for.</summary>
    public void Flush()
    {
        if (_pending.Count == 0) return;
        var changes = new Dictionary<string, Action<KeyItemViewModel>>(_pending);
        _pending.Clear();

        var keys = _canvas.EditableSelection();
        if (keys.Count == 0) return;
        foreach (var (property, change) in changes)
        {
            _canvas.RecordLookEdit(property);
            foreach (var key in keys) change(key);
        }
        Refresh();
    }

    public void Refresh() => OnPropertyChanged(string.Empty);   // everything here is read from the first key
}
