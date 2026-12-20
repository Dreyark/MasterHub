using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>The look for new keys belongs to the active profile (T-21 f).</summary>
public partial class CanvasViewModel : INewKeyLookStore
{
    NewKeyLookModel? INewKeyLookStore.NewKeyLook
    {
        get => _profileService.GetActiveProfile().NewKeyLook;
        set
        {
            var profile = _profileService.GetActiveProfile();
            profile.NewKeyLook = value;
            _profileService.SaveProfile(profile);
        }
    }
}
