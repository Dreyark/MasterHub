using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MasterHub.Core.Editing;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;
using MasterHub.Core.Rendering.Icons;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Keys saved as pictures (T-21b): one key as a PNG, the keys of the view shown as an icon pack. The picture is the one on the deck.</summary>
public partial class CanvasViewModel
{
    /// <summary>A name for the pack: the profile, and the page or folder when there is more than one page.</summary>
    public string IconPackName
    {
        get
        {
            string profile = _profileService.GetActiveProfile().Name;
            if (IsInsideFolder) return $"{profile} - {CurrentFolderName}";
            return TotalPagesCount > 1 ? $"{profile} {CurrentPageIndex + 1}" : profile;
        }
    }

    public string KeyPictureName(KeyItemViewModel key)
    {
        string title = key.DisplayTitle.ReplaceLineEndings(" ").Trim();
        return title.Length > 0 ? title : string.Format(LocalizationService.Instance.GetString("KeyExport_Key", "Key {0}"), key.Number);
    }

    public bool SaveKeyPicture(KeyItemViewModel? key, string path)
    {
        if (key?.RenderedJpegBytes is not { } picture) return false;
        return Export(path, () => IconPackWriter.SavePng(path, picture),
            string.Format(LocalizationService.Instance.GetString("KeyExport_PictureSaved", "Saved: {0}"), Path.GetFileName(path)));
    }

    /// <summary>The keys of this page (or folder) with something on them; the folder's "back" key is not one of them.</summary>
    public IReadOnlyList<KeyPicture> PicturesOfThisView()
    {
        var models = BuildKeyAssignments();
        return Keys
            .Where(k => CanEditKey(k.Index) && k.RenderedJpegBytes != null && !KeyEditing.IsEmpty(KeyEditing.Get(models, k.Index)))
            .Select(k => new KeyPicture(KeyPictureName(k), new[] { k.AssignedAction.ToString() }, k.RenderedJpegBytes!))
            .ToList();
    }

    public bool SaveViewAsIconPack(string path)
    {
        var pictures = PicturesOfThisView();
        if (pictures.Count == 0) return false;
        return Export(path, () => IconPackWriter.SavePack(path, IconPackName, pictures),
            string.Format(LocalizationService.Instance.GetString("KeyExport_PackSaved", "Icon pack saved: {0} ({1} icons)"), Path.GetFileName(path), pictures.Count));
    }

    private bool Export(string path, Action save, string done)
    {
        try
        {
            save();
            Notices.Post(NoticeLevel.Info, done, "keyexport");
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MasterHub.Core.Diagnostics.AppLog.Write($"[KeyExport] not saved: {ex.GetType().Name}");
            Notices.Post(NoticeLevel.Error,
                string.Format(LocalizationService.Instance.GetString("KeyExport_Failed", "The file could not be saved: {0}"), Path.GetFileName(path)), "keyexport");
            return false;
        }
    }
}
