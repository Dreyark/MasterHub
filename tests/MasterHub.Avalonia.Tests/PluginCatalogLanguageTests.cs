using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Localization;

namespace MasterHub.UiTests;

/// <summary>"All" and "Other" in the plugin catalog are our words: they follow the language and never decide what is shown.</summary>
public sealed class PluginCatalogLanguageTests
{
    private sealed class Catalog : IPluginCatalogService
    {
        public Task<IReadOnlyList<PluginCatalogEntry>> GetCatalogAsync(bool forceRefresh = false, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<PluginCatalogEntry>>(new[]
            {
                new PluginCatalogEntry { Id = "a", Name = "A", Category = "Audio" },
                new PluginCatalogEntry { Id = "b", Name = "B", Category = "" },
            });

        public Task<string?> DownloadPluginPackageAsync(PluginCatalogEntry entry, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public void Dispose() { }
    }

    private static string[] Shown(PluginCatalogViewModel vm) => vm.FilteredPlugins.Select(p => p.Id).ToArray();

    [AvaloniaFact]
    public async Task TheFilter_KeepsWorking_WhenTheLanguageChanges()
    {
        try
        {
            LocalizationService.LanguageHere.Value = "pl";
            var vm = new PluginCatalogViewModel(new Catalog());
            await vm.LoadCatalogAsync();
            Dispatcher.UIThread.RunJobs();
            vm.OnLanguageChanged();
            Assert.Equal(new[] { "Wszystkie", "Audio", "Inne" }, vm.Categories);
            Assert.Equal(("Wszystkie", 2), (vm.SelectedCategory, Shown(vm).Length));

            LocalizationService.LanguageHere.Value = "en";
            vm.OnLanguageChanged();
            Assert.Equal(new[] { "All", "Audio", "Other" }, vm.Categories);
            Assert.Equal(("All", 2), (vm.SelectedCategory, Shown(vm).Length));

            vm.SelectedCategory = "Other";
            Assert.Equal(new[] { "b" }, Shown(vm));

            vm.SelectedCategory = "Audio";
            LocalizationService.LanguageHere.Value = "de";
            vm.OnLanguageChanged();
            Assert.Equal(("Audio", "a"), (vm.SelectedCategory, Shown(vm).Single()));
        }
        finally { LocalizationService.LanguageHere.Value = null; }
    }
}
