using System;
using System.Linq;
using System.Threading.Tasks;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Localization;
using MasterHub.Core.Profiles.Packages;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Importing a <c>.mhdeck</c> package (T-09): checked first, and anything that can run a program is shown before it is saved.</summary>
public partial class ProfilesPageViewModel
{
    private string _previewStatus = "";

    /// <summary>
    /// How to try an imported profile on the deck before it is saved; returns <c>null</c> when that is not possible now (the tour is
    /// open), and the profile is then saved at once. Not set: saved at once.
    /// </summary>
    public Func<Action<MasterHub.Core.Profiles.ProfileModel>?>? PreviewOnDeck { get; set; }

    /// <summary>Takes the window to the deck (after a preview with nothing to read on this page).</summary>
    public Action? ShowDeck { get; set; }

    /// <summary>The preview was kept or thrown away: the note about it is out of date.</summary>
    public void EndImportPreview()
    {
        if (_previewStatus.Length > 0 && StatusMessage == _previewStatus) StatusMessage = "";
        _previewStatus = "";
    }

    /// <summary>Shows what the profile can run, open or type and asks first; <c>false</c> = nothing is imported.</summary>
    private async Task<bool> AllowProgramsAsync(System.Collections.Generic.IReadOnlyList<ProgramRisk> risks)
    {
        if (risks.Count == 0 || await _confirmDialog.ConfirmAsync(ConfirmRequests.ImportPrograms(risks), TimeSpan.FromMinutes(2))) return true;

        StatusIsError = false;
        StatusMessage = LocalizationService.Instance.GetString("Profiles_ImportCancelled", "Import cancelled – nothing was saved.");
        return false;
    }

    private async Task ImportPackageAsync(string path)
    {
        var loc = LocalizationService.Instance;
        try
        {
            var preview = _packages!.Inspect(path);
            if (!await AllowProgramsAsync(preview.Risks)) return;

            if (PreviewOnDeck?.Invoke() is { } show)
            {
                var draft = _packages.Prepare(preview);
                show(draft);

                StatusIsError = false;
                _previewStatus = string.Format(loc.GetString("Profiles_ImportPreview", "\"{0}\" is on the deck as a preview. Nothing is saved until you choose Keep."), draft.Name);
                if (preview.MissingPictures > 0)
                    _previewStatus += " " + string.Format(loc.GetString("Profiles_ImportPreviewMissing", "{0} picture(s) were not in the package."), preview.MissingPictures);
                StatusMessage = _previewStatus;

                // the list of what this PC lacks is read here; with nothing on it, the deck is what there is to look at
                if (await RunCheckAsync(draft) == 0) ShowDeck?.Invoke();
                return;
            }

            var imported = _packages.Commit(preview);
            RefreshProfiles();
            var item = Profiles.FirstOrDefault(p => p.Id == imported.Id);
            if (item != null) ActivateProfile(item);

            StatusIsError = false;
            StatusMessage = preview.MissingPictures > 0
                ? string.Format(loc.GetString("Profiles_ImportedMissing", "Profile imported. {0} picture(s) were not in the package; those keys keep their icon and label."), preview.MissingPictures)
                : loc.GetString("Profiles_ImportSuccess", "Pomyślnie zaimportowano profil.");
            await RunCheckAsync(imported);   // T-34 #9: what this PC lacks for the imported profile
        }
        catch (PackageException ex)
        {
            StatusIsError = true;
            StatusMessage = ex.Message;
        }
        catch (Exception ex)
        {
            StatusIsError = true;
            StatusMessage = loc.GetString("Profiles_ImportError", "Błąd podczas importu profilu: ") + ex.Message;
        }
    }
}
