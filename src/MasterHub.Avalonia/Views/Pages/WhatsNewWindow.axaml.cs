using MasterHub.Avalonia.ViewModels;

namespace MasterHub.Avalonia.Views.Pages;

/// <summary>"What's new" after an update (T-32).</summary>
public partial class WhatsNewWindow : global::Avalonia.Controls.Window
{
    public WhatsNewWindow()
    {
        InitializeComponent();
    }

    public WhatsNewWindow(WhatsNewViewModel viewModel) : this()
    {
        DataContext = viewModel;
        viewModel.RequestClose = Close;
        Title = viewModel.Title;
    }
}
