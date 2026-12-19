using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Looks;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>
/// "When" rules of a knob's LED ring or of the dial (T-12). The same rules a key has (<see cref="KeyLookRule"/>, evaluated by the same
/// <see cref="KeyLookEvaluator"/>), but here only the colour counts: while a condition holds, the ring (or the dial) shows the rule's colour.
/// Rules are layers, a later rule wins; nothing is lit until the user adds a rule.
/// </summary>
public sealed partial class ControlLooks : ObservableObject
{
    /// <summary>A new rule starts orange ("needs your attention"), so adding one visibly does something.</summary>
    public const string DefaultRuleColor = "#FF9800";

    public List<KeyLookRule> Rules { get; private set; } = new();

    public ObservableCollection<LookRuleItemViewModel> Items { get; } = new();

    /// <summary>Remembers which metric rules are "on" (hysteresis), as on a key.</summary>
    public KeyLookState State { get; private set; } = new();

    /// <summary>What the rules that hold look like right now (not saved): the signature tells when it changed.</summary>
    public string AppliedSignature { get; set; } = "";

    /// <summary>The colour of the rules that hold, or <c>null</c> when none does (the control shows its own colour).</summary>
    public string? AppliedColor { get; set; }

    private readonly Func<string> _hint;

    /// <param name="hint">The text that explains what the rules do here (a ring and the dial differ); asked for each time, so it follows the language.</param>
    public ControlLooks(Func<string>? hint = null) => _hint = hint ?? (() => "");

    public string Hint => _hint();

    public bool HasRules => Rules.Count > 0;

    /// <summary>Called when the rules were edited (the owner shows the control as it should be now and the canvas saves).</summary>
    public Action? Changed { get; set; }

    [RelayCommand]
    private void Add()
    {
        var rule = new KeyLookRule { BackgroundColorHex = DefaultRuleColor, When = new KeyLookCondition { Kind = LookConditionKind.None } };
        Rules.Add(rule);
        Items.Add(new LookRuleItemViewModel(rule, NotifyChanged));
        NotifyChanged();
    }

    [RelayCommand]
    private void Remove(LookRuleItemViewModel? item)
    {
        if (item == null) return;
        Rules.Remove(item.Rule);
        Items.Remove(item);
        NotifyChanged();
    }

    /// <summary>The rules to save, or <c>null</c> when there are none (an old-style control stays old-style).</summary>
    public List<KeyLookRule>? ToModel() => Rules.Count == 0 ? null : Rules;

    public void Load(List<KeyLookRule>? rules)
    {
        Rules = rules ?? new List<KeyLookRule>();
        Items.Clear();
        foreach (var rule in Rules) Items.Add(new LookRuleItemViewModel(rule, NotifyChanged));
        State = new KeyLookState();
        AppliedSignature = "";
        AppliedColor = null;
        OnPropertyChanged(nameof(HasRules));   // loading is not an edit: nothing is saved
    }

    private void NotifyChanged()
    {
        State.Reset();
        AppliedSignature = "";   // forces the next evaluation to apply what the (edited) rules say
        AppliedColor = null;     // until then the control shows its own colour
        OnPropertyChanged(nameof(HasRules));
        Changed?.Invoke();
    }
}
