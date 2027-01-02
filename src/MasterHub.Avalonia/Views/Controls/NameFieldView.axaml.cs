using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using MasterHub.Avalonia.ViewModels.Inspector;
using MasterHub.Core.Integrations;
using Microsoft.Extensions.DependencyInjection;

namespace MasterHub.Avalonia.Views.Controls;

/// <summary>A field for a name that can also be chosen from a list.</summary>
public partial class NameFieldView : UserControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<NameFieldView, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string?> HintProperty = AvaloniaProperty.Register<NameFieldView, string?>(nameof(Hint));
    public static readonly StyledProperty<NameKind> KindProperty = AvaloniaProperty.Register<NameFieldView, NameKind>(nameof(Kind));

    /// <summary>From an action, a turn job or the target of a fader to the kind of name it asks for.</summary>
    public static readonly IValueConverter KindOf = new FuncValueConverter<object?, NameKind>(NameKinds.Of);

    private readonly NamePickerViewModel _picker = new();

    public NameFieldView()
    {
        InitializeComponent();
        ListPanel.DataContext = _picker;
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Hint { get => GetValue(HintProperty); set => SetValue(HintProperty, value); }
    public NameKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    /// <summary>Where the names come from; the running app sets nothing here.</summary>
    internal INameLists? Lists { get; set; }

    internal NamePickerViewModel Picker => _picker;

    /// <summary>A name is about to be taken from the list, not typed.</summary>
    public event Action<NameChoice>? Chosen;

    internal void Choose(NameChoice choice)
    {
        Chosen?.Invoke(choice);   // before the field changes: the title a key has by itself depends on what is in it
        SetCurrentValue(TextProperty, choice.Value);
        ListButton.Flyout?.Hide();
    }

    private async void OnListOpened(object? sender, EventArgs e)
    {
        SearchBox.Focus();
        await _picker.LoadAsync(Lists ?? App.Services?.GetService<INameLists>(), Kind);
    }

    private void OnListClosed(object? sender, EventArgs e) => _picker.Stop();

    private void OnNameTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is NameChoice choice) Choose(choice);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _picker.Results.FirstOrDefault() is { } first) Choose(first);
        else if (e.Key == Key.Down && _picker.Results.Count > 0)
        {
            NamesList.SelectedIndex = 0;
            NamesList.ContainerFromIndex(0)?.Focus(NavigationMethod.Directional);
        }
        else return;
        e.Handled = true;
    }

    private void OnNamesKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || NamesList.SelectedItem is not NameChoice choice) return;
        Choose(choice);
        e.Handled = true;
    }
}
