using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Localization;
using MasterHub.Core.Rendering;
using MasterHub.Core.Rendering.Icons;
using SkiaSharp;

namespace MasterHub.Avalonia.ViewModels.Inspector;

/// <summary>Where the picker takes its icons from: the built-in library (no pack) or an imported pack.</summary>
public sealed record IconSource(string Title, IconPack? Pack)
{
    public override string ToString() => Title;
}

/// <summary>Icon packs in the picker (T-21b): choose one, add one from a file, remove one.</summary>
public partial class IconPickerViewModel
{
    private readonly IconPackStore _packs;

    public ObservableCollection<IconSource> Sources { get; } = new();

    [ObservableProperty]
    private IconSource? _source;

    [ObservableProperty]
    private string _packStatus = "";

    public bool IsLibrarySource => Source?.Pack == null;

    public string PackAuthor => Source?.Pack?.Author is { Length: > 0 } author
        ? string.Format(LocalizationService.Instance.GetString("IconPack_ByAuthor", "by {0}"), author)
        : "";

    /// <summary>A picture of a pack was chosen: its path.</summary>
    public event Action<string>? PickedPicture;

    partial void OnSourceChanged(IconSource? value)
    {
        OnPropertyChanged(nameof(IsLibrarySource));
        OnPropertyChanged(nameof(PackAuthor));
        Refresh();
    }

    /// <summary>Read again when the picker opens: a pack may have been added on another key.</summary>
    public void ReloadSources(string? select = null)
    {
        select ??= Source?.Pack?.Id;
        Sources.Clear();
        Sources.Add(new IconSource(LocalizationService.Instance.GetString("IconPack_Library", "Built-in (Lucide)"), null));
        foreach (var pack in _packs.All()) Sources.Add(new IconSource(pack.Name, pack));
        Source = Sources.FirstOrDefault(s => s.Pack?.Id == select) ?? Sources[0];
        Refresh();
    }

    public async Task ImportPackAsync(string file)
    {
        PackStatus = LocalizationService.Instance.GetString("IconPack_Importing", "Adding the pack…");
        var (message, pack) = await ImportAsync(_packs, file);
        if (pack != null) ReloadSources(pack.Id);
        PackStatus = message;
    }

    /// <summary>Adds a pack and says in words how it went; the pack is null when it was not added.</summary>
    public static async Task<(string Message, IconPack? Pack)> ImportAsync(IconPackStore packs, string file)
    {
        var loc = LocalizationService.Instance;
        try
        {
            var pack = await Task.Run(() => packs.Import(file));
            return (string.Format(loc.GetString("IconPack_Imported", "{0}: {1} icons"), pack.Name, pack.Icons.Count), pack);
        }
        catch (IconPackException ex)
        {
            return (ex.Problem switch
            {
                IconPackProblem.NoPictures => loc.GetString("IconPack_Empty", "The pack has no pictures the deck can show."),
                IconPackProblem.TooLarge => loc.GetString("IconPack_TooLarge", "The pack is too large."),
                _ => loc.GetString("IconPack_NotAPack", "This file is not an icon pack.")
            }, null);
        }
    }

    [RelayCommand]
    private void RemovePack()
    {
        if (Source?.Pack is not { } pack) return;
        try { _packs.Remove(pack.Id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MasterHub.Core.Diagnostics.AppLog.Write($"[IconPacks] not removed: {ex.GetType().Name}");
        }
        PackStatus = "";
        ReloadSources();
    }

    private void AddPackResults()
    {
        string query = Query.Trim();
        var found = Source!.Pack!.Icons.Where(i => query.Length == 0 ||
                i.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.Tags.Any(t => t.Contains(query, StringComparison.OrdinalIgnoreCase)))
            .Take(MaxResults);
        foreach (var icon in found) Results.Add(new IconChoice(icon.Path, icon.Name, PackPreview(icon.Path)));
    }

    private void PickPackIcon(string path)
    {
        if (Source?.Pack?.Icons.Any(i => i.Path == path) == true) PickedPicture?.Invoke(path);
    }

    private Bitmap? PackPreview(string path)
    {
        if (_previews.TryGetValue(path, out var cached)) return cached;
        Bitmap? bitmap = null;
        try
        {
            using SKBitmap? full = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
                ? SvgRasterizer.RasterizeSvg(path, PreviewSize, PreviewSize)
                : SKBitmap.Decode(path);
            if (full != null)
            {
                using var small = full.Resize(new SKImageInfo(PreviewSize, PreviewSize), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                using var data = small.Encode(SKEncodedImageFormat.Png, 100);
                using var stream = new MemoryStream(data.ToArray());
                bitmap = new Bitmap(stream);
            }
        }
        catch
        {
            bitmap = null;   // a broken picture: an empty button
        }
        _previews[path] = bitmap;
        return bitmap;
    }
}
