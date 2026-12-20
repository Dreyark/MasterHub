using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Localization;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.Avalonia.Views.Canvas;

/// <summary>"Save picture" and "Save page as icon pack" of the key's menu (T-21b).</summary>
public partial class KeyItemView
{
    private async void OnMenuSavePicture(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (FindCanvas() is not { } canvas || Key() is not { } key) return;
            string? path = await AskWhereAsync("KeyExport_Picture", IconPackWriter.Slug(canvas.KeyPictureName(key), $"key-{key.Number}"), "png", "PNG");
            if (path != null) canvas.SaveKeyPicture(key, path);
        }
        catch (Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    private async void OnMenuSavePack(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (FindCanvas() is not { } canvas) return;
            string? path = await AskWhereAsync("KeyExport_Pack", IconPackWriter.Slug(canvas.IconPackName, "icons"), "streamDeckIconPack", "Stream Deck icon pack");
            if (path != null) canvas.SaveViewAsIconPack(path);
        }
        catch (Exception swallowed) { AppLog.Ignored(swallowed); }
    }

    private async Task<string?> AskWhereAsync(string titleKey, string name, string extension, string kind)
    {
        if (TopLevel.GetTopLevel(this) is not { } window) return null;
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = LocalizationService.Instance.GetString(titleKey, kind),
            DefaultExtension = extension,
            SuggestedFileName = $"{name}.{extension}",
            FileTypeChoices = new[] { new FilePickerFileType($"{kind} (*.{extension})") { Patterns = new[] { "*." + extension } } }
        });
        return file?.Path.LocalPath;
    }
}
