using System;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.Views.Pages;

public partial class DiagnosticsReportCardView : UserControl
{
    public DiagnosticsReportCardView()
    {
        InitializeComponent();
    }

    // the clipboard belongs to the window, so copying happens in the view
    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DiagnosticsPageViewModel vm || !vm.HasReport) return;
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
            await clipboard.SetTextAsync(vm.Report);
            vm.ReportStatus = LocalizationService.Instance.GetString("Diag_ReportCopied", "Copied.");
        }
        catch (Exception ex)
        {
            vm.ReportStatus = ex.Message;
        }
    }
}
