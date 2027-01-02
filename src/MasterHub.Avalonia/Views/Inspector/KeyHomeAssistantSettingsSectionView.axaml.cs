using Avalonia.Controls;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Core.Integrations;

namespace MasterHub.Avalonia.Views.Inspector;

public partial class KeyHomeAssistantSettingsSectionView : UserControl
{
    public KeyHomeAssistantSettingsSectionView()
    {
        InitializeComponent();
    }

    private void OnNameChosen(NameChoice choice) => (DataContext as KeyItemViewModel)?.NameAfter(choice);
}
