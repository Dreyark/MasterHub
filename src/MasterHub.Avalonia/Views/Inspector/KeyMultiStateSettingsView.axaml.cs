using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Inspector;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.Views.Inspector;

public partial class KeyMultiStateSettingsView : UserControl
{
    public KeyMultiStateSettingsView()
    {
        InitializeComponent();
    }

    private async void OnChoosePictureClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Control { DataContext: StateStepItemViewModel item } || TopLevel.GetTopLevel(this) is not { } top) return;

            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = LocalizationService.Instance.GetString("States_PictureTitle", "Choose a picture for this state"),
                AllowMultiple = false,
                FileTypeFilter = new[] { FilePickerFileTypes.ImageAll }
            });
            if (files.Count > 0) item.SetPicture(files[0].Path.LocalPath);
        }
        catch (System.Exception ex) { AppLog.Ignored(ex); }
    }

    private void OnRemovePictureClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: StateStepItemViewModel item }) item.SetPicture(null);
    }

    /// <summary>"Change…" on a state card: opens the Action library for that state.</summary>
    private void OnChooseActionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not KeyItemViewModel key || sender is not Control { DataContext: StateStepItemViewModel item }) return;
        key.EditingStateSlot = item.Number - 1;

        for (Visual? current = this; current != null; current = current.GetVisualParent())
        {
            if (current is Control { DataContext: InspectorViewModel inspector })
            {
                inspector.OpenActionLibrary();
                return;
            }
        }
    }
}
