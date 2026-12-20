using System;
using System.Collections.Generic;
using System.Linq;
using MasterHub.Core.Editing;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>
/// Several keys selected at once (T-21 e): Ctrl + click adds or takes away one, Shift + click a rectangle, Ctrl+A all. The first
/// one stays <see cref="SelectedKey"/>; the editing commands and <see cref="MultiEdit"/> work on all of them.
/// </summary>
public partial class CanvasViewModel
{
    private static readonly TimeSpan OneLookEdit = TimeSpan.FromSeconds(2);

    private MultiKeyEditViewModel? _multiEdit;
    private (string Property, DateTime At) _lastLookEdit;

    public MultiKeyEditViewModel MultiEdit => _multiEdit ??= new MultiKeyEditViewModel(this);

    public IReadOnlyList<KeyItemViewModel> SelectedKeys => Keys.Where(k => k.IsSelected).ToList();

    public bool IsMultiSelection => IsKeySelected && Keys.Count(k => k.IsSelected) > 1;

    /// <summary>One key: the full inspector. (A key just reloaded is still the selected one, without its highlight.)</summary>
    public bool IsSingleKeySelected => IsKeySelected && !IsMultiSelection;

    public void ToggleKeySelection(KeyItemViewModel key)
    {
        if (SelectedKey is not { } first)
        {
            SelectKey(key);
            return;
        }

        _multiEdit?.Flush();
        first.IsSelected = true;
        if (!key.IsSelected)
        {
            key.IsSelected = true;
        }
        else
        {
            key.IsSelected = false;
            if (ReferenceEquals(key, first)) SelectedElement = Keys.FirstOrDefault(k => k.IsSelected);
        }
        NotifySelectionChanged();
    }

    public void SelectKeysTo(KeyItemViewModel key)
    {
        if (SelectedKey is not { } first) SelectKey(key);
        else SelectKeys(KeyEditing.Rectangle(first.Index, key.Index, KeypadColumns, Keys.Count), first.Index);
    }

    public void SelectAllKeys() => SelectKeys(Enumerable.Range(0, Keys.Count).ToList(), SelectedKey?.Index);

    private void SelectKeys(IReadOnlyCollection<int> indices, int? first = null)
    {
        var keys = Keys.Where(k => indices.Contains(k.Index)).ToList();
        if (keys.Count == 0) return;

        ClearSelection();
        foreach (var key in keys) key.IsSelected = true;
        SelectedElement = keys.FirstOrDefault(k => k.Index == first) ?? keys[0];
        NotifySelectionChanged();
    }

    /// <summary>What a command on <paramref name="key"/> works on: the whole selection when the key is part of it, else that key.</summary>
    private IReadOnlyList<int> TargetsOf(KeyItemViewModel? key)
    {
        key ??= SelectedKey;
        if (key == null) return Array.Empty<int>();
        if (!key.IsSelected || !IsMultiSelection) return CanEditKey(key.Index) ? new[] { key.Index } : Array.Empty<int>();
        return SelectedKeys.Select(k => k.Index).Where(CanEditKey).ToList();
    }

    /// <summary>The selected keys that may be changed (not the "back" key of a folder).</summary>
    internal IReadOnlyList<KeyItemViewModel> EditableSelection() => SelectedKeys.Where(k => CanEditKey(k.Index)).ToList();

    /// <summary>One undo step before a look is changed on several keys; dragging in a colour picker stays one step.</summary>
    internal void RecordLookEdit(string property)
    {
        EnsureHistoryView();
        var now = DateTime.UtcNow;
        bool same = _lastLookEdit.Property == property && now - _lastLookEdit.At < OneLookEdit;
        _lastLookEdit = (property, now);
        if (same) return;

        _editHistory.Record(Snapshot());
        NotifyEditState();
    }

    /// <summary>Gives the look of the first selected key to the others.</summary>
    public void SpreadLook()
    {
        if (!IsMultiSelection || SelectedKey is not { } first) return;
        var targets = TargetsOf(first).Where(i => i != first.Index).ToList();
        Edit(models =>
        {
            var source = KeyEditing.Clone(KeyEditing.Get(models, first.Index), first.Index);
            foreach (int i in targets) KeyEditing.PasteLook(source, KeyEditing.Get(models, i));
        });
    }

    private void NotifyMultiSelection()
    {
        _lastLookEdit = default;
        OnPropertyChanged(nameof(SelectedKeys));
        OnPropertyChanged(nameof(IsMultiSelection));
        OnPropertyChanged(nameof(IsSingleKeySelected));
        if (IsMultiSelection || _multiEdit != null) MultiEdit.Refresh();
    }
}
