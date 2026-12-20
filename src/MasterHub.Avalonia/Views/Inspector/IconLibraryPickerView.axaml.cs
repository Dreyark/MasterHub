using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MasterHub.Avalonia.ViewModels.Inspector;

namespace MasterHub.Avalonia.Views.Inspector;

public partial class IconLibraryPickerView : UserControl
{
    public IconLibraryPickerView()
    {
        InitializeComponent();
    }

    // Click handlers instead of bindings through the parent: no binding errors while the picker has no data context.
    private void OnIconClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name } && DataContext is IconPickerViewModel vm)
        {
            vm.PickCommand.Execute(name);
        }
    }

    // the window's own dialog: this view sits in a flyout, which closes when the dialog takes the focus
    private async void OnAddPackClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is not IconPickerViewModel vm) return;
            var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (window == null) return;

            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Stream Deck icon pack") { Patterns = new[] { "*.streamDeckIconPack", "*.zip" } } }
            });
            if (files.Count > 0) await vm.ImportPackAsync(files[0].Path.LocalPath);
        }
        catch (System.Exception ex)
        {
            MasterHub.Core.Diagnostics.AppLog.Write($"[IconPacks] not added: {ex.GetType().Name}");
        }
    }

    private void OnTintClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string hex } && DataContext is IconPickerViewModel vm)
        {
            vm.SelectTintCommand.Execute(hex);
        }
    }
}
