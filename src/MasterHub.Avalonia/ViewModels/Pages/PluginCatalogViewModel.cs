using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Pages;

public partial class PluginCatalogViewModel : ObservableObject
{
    private readonly IPluginCatalogService _catalogService;
    private readonly IStreamDeckPluginHost? _streamDeckHost;
    private readonly Action? _onPluginInstalledCallback;
    private readonly List<PluginCatalogItemViewModel> _allEntries = new();
    private bool _hasLoadedOnce;

    public ObservableCollection<PluginCatalogItemViewModel> FilteredPlugins { get; } = new();
    public ObservableCollection<string> Categories { get; } = new();

    private static string AllCategories => LocalizationService.Instance.GetString("Cat_All", "All");

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _selectedCategory = AllCategories;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "";

    public PluginCatalogViewModel(
        IPluginCatalogService catalogService,
        IStreamDeckPluginHost? streamDeckHost = null,
        Action? onPluginInstalledCallback = null)
    {
        _catalogService = catalogService;
        _streamDeckHost = streamDeckHost;
        _onPluginInstalledCallback = onPluginInstalledCallback;

        Categories.Add(AllCategories);
    }

    /// <summary>"All" and "Other" are the only names here that are ours; the rest comes from the catalog.</summary>
    public void OnLanguageChanged() => FillCategories();

    private void FillCategories()
    {
        string selected = SelectedCategory;
        Categories.Clear();   // the list on the page drops its selection here
        Categories.Add(AllCategories);
        foreach (var c in _allEntries.Select(e => e.Category).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c)) Categories.Add(c);
        SelectedCategory = Categories.Contains(selected) ? selected : AllCategories;
        ApplyFilter();
    }

    public async Task EnsureCatalogLoadedAsync()
    {
        if (_hasLoadedOnce || IsLoading) return;
        await LoadCatalogAsync().ConfigureAwait(false);
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedCategoryChanged(string value) => ApplyFilter();

    [RelayCommand]
    public async Task LoadCatalogAsync(bool forceRefresh = false)
    {
        if (IsLoading) return;
        _hasLoadedOnce = true;
        IsLoading = true;
        StatusMessage = MasterHub.Core.Localization.LocalizationService.Instance.GetString("Catalog_Loading", "Loading the online plugin catalog...");

        try
        {
            var entries = await _catalogService.GetCatalogAsync(forceRefresh).ConfigureAwait(false);
            var installedUuids = _streamDeckHost?.InstalledPlugins.Select(p => p.PluginUuid).ToHashSet(StringComparer.OrdinalIgnoreCase)
                                 ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var items = entries.Select(e => new PluginCatalogItemViewModel(e, installedUuids.Contains(e.Id), InstallPluginAsync)).ToList();

            Dispatcher.UIThread.Post(() =>
            {
                _allEntries.Clear();
                _allEntries.AddRange(items);

                FillCategories();
                StatusMessage = string.Format(MasterHub.Core.Localization.LocalizationService.Instance.GetString("Catalog_Loaded", "Plugins loaded from the online catalog: {0}"), _allEntries.Count);
            });
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                StatusMessage = string.Format(MasterHub.Core.Localization.LocalizationService.Instance.GetString("Catalog_LoadError", "The catalog could not be downloaded: {0}"), ex.Message);
            });
        }
        finally
        {
            Dispatcher.UIThread.Post(() => IsLoading = false);
        }
    }

    [RelayCommand]
    public async Task InstallPluginAsync(PluginCatalogItemViewModel? item)
    {
        if (item == null || item.IsInstalling || item.IsInstalled || _streamDeckHost == null) return;

        item.IsInstalling = true;
        StatusMessage = string.Format(LocalizationService.Instance.GetString("Catalog_DownloadingName", "Downloading {0}…"), item.Name);

        try
        {
            string? pkgPath = await _catalogService.DownloadPluginPackageAsync(item.Entry).ConfigureAwait(false);
            if (string.IsNullOrEmpty(pkgPath) || !File.Exists(pkgPath))
            {
                Dispatcher.UIThread.Post(() =>
                {
                    StatusMessage = string.Format(MasterHub.Core.Localization.LocalizationService.Instance.GetString("Catalog_DownloadFailed", "The package for {0} could not be downloaded from its repository."), item.Name);
                    item.IsInstalling = false;
                });
                return;
            }

            Dispatcher.UIThread.Post(() => StatusMessage = string.Format(LocalizationService.Instance.GetString("Catalog_InstallingName", "Installing {0}…"), item.Name));
            var installed = await _streamDeckHost.InstallPluginPackageAsync(pkgPath).ConfigureAwait(false);

            try { File.Delete(pkgPath); } catch (System.Exception swallowed) { AppLog.Ignored(swallowed); }

            if (installed != null)
            {
                var outcome = await PluginInstallFollowUp.RunAsync(_streamDeckHost, installed).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    item.IsInstalled = !outcome.Removed;
                    item.IsInstalling = false;
                    StatusMessage = outcome.Message;
                    _onPluginInstalledCallback?.Invoke();
                });
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    item.IsInstalling = false;
                    StatusMessage = string.Format(MasterHub.Core.Localization.LocalizationService.Instance.GetString("Catalog_BadArchive", "{0} could not be installed: the plugin archive has the wrong format."), item.Name);
                });
            }
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                item.IsInstalling = false;
                StatusMessage = ex is PluginInUseException inUse
                    ? PluginTexts.InUse(inUse)
                    : string.Format(MasterHub.Core.Localization.LocalizationService.Instance.GetString("Error_Generic", "Error: {0}"), ex.Message);
            });
        }
    }

    public void UpdateInstalledStates()
    {
        if (_streamDeckHost == null) return;
        var installedUuids = _streamDeckHost.InstalledPlugins.Select(p => p.PluginUuid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _allEntries)
        {
            item.IsInstalled = installedUuids.Contains(item.Id);
            // T-31 e: the badge of the compatibility check, known once the plugin (its manifest) is here
            item.CompatBadge = item.IsInstalled ? PluginTexts.Verdict(_streamDeckHost.CheckCompatibility(item.Id).Verdict) : "";
        }
    }

    private void ApplyFilter()
    {
        FilteredPlugins.Clear();
        string query = SearchText?.Trim().ToLowerInvariant() ?? "";
        string cat = SelectedCategory ?? AllCategories;

        foreach (var item in _allEntries)
        {
            if (cat != AllCategories && !item.Category.Equals(cat, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query))
            {
                bool matches = item.Name.ToLowerInvariant().Contains(query) ||
                               item.Author.ToLowerInvariant().Contains(query) ||
                               item.Description.ToLowerInvariant().Contains(query);
                if (!matches) continue;
            }

            FilteredPlugins.Add(item);
        }
    }
}
