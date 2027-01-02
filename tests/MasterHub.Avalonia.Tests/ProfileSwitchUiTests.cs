using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>Switching profiles on the Profiles page never brings back an older version of one: the list there is read once and gets old.</summary>
public sealed class ProfileSwitchUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_switch_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private MainViewModel Open()
    {
        var main = StudioShotTests.BuildMain(_dir, NavigationPage.Profiles);
        main.Profiles.NewProfileName = "Work";
        main.Profiles.CreateProfile();
        DeckRig.Pump();
        return main;
    }

    /// <summary>What is in the files now, read by a fresh service.</summary>
    private ProfileModel Saved(string name) => new ProfileService(_dir, new SecretProtectionService()).GetAllProfiles().Single(p => p.Name == name);

    private static void Click(MainViewModel main, string name)
    {
        main.Profiles.ActivateProfile(main.Profiles.Profiles.Single(p => p.Name == name));
        DeckRig.Pump();
    }

    [AvaloniaFact]
    public void AnEditedProfile_IsStillEdited_AfterGoingAwayAndBack()
    {
        var main = Open();
        string home = main.Profiles.Profiles.Single(p => p.Name != "Work").Name;

        main.Canvas.Keys[3].AssignedAction = DeckActionType.MediaNext;
        Click(main, home);
        Assert.NotEqual(DeckActionType.MediaNext, main.Canvas.Keys[3].AssignedAction);
        Click(main, "Work");

        Assert.Equal(DeckActionType.MediaNext, main.Canvas.Keys[3].AssignedAction);
        main.Canvas.SaveCurrentStateToActiveProfile();
        Assert.Equal(DeckActionType.MediaNext, Saved("Work").Pages[0].Keys[3].Action);
        Assert.DoesNotContain(Saved(home).Pages.SelectMany(p => p.Keys), k => k.Action == DeckActionType.MediaNext);
    }

    [AvaloniaFact]
    public void WithSyncedBrightness_AProfileKeepsTheBrightnessOfEachModule()
    {
        using var rig = new DeckRig();
        var other = rig.Save("Other", Array.Empty<KeyAssignmentModel>());
        other.Sliders = Enumerable.Range(0, 5).Select(i => new SliderAssignmentModel { Index = i, Brightness = 20 }).ToList();
        (other.BaseBrightness, other.KeypadBrightness) = (50, 90);
        rig.Profiles.SaveProfile(other);
        rig.Canvas.IsSyncBrightness = true;

        rig.Pick(other);
        rig.Canvas.SaveCurrentStateToActiveProfile();

        var saved = rig.Profiles.GetAllProfiles().Single(p => p.Id == other.Id);
        Assert.All(saved.Sliders, s => Assert.Equal(20, s.Brightness));
        Assert.Equal((50, 90), (saved.BaseBrightness, saved.KeypadBrightness));

        rig.Canvas.KeypadBrightness = 70;   // the user moves it: now it goes to every module
        Assert.Equal(70, rig.Canvas.BaseStation.Brightness);
        Assert.All(rig.Canvas.Sliders, s => Assert.Equal(70, s.Brightness));
    }

    [AvaloniaFact]
    public void ClickingTheProfileThatIsOnTheDeck_KeepsWhatWasJustEdited()
    {
        var main = Open();
        main.Canvas.Keys[3].AssignedAction = DeckActionType.MediaNext;

        Click(main, "Work");

        Assert.Equal(DeckActionType.MediaNext, main.Canvas.Keys[3].AssignedAction);
        Assert.Equal(DeckActionType.MediaNext, Saved("Work").Pages[0].Keys[3].Action);
    }

    [AvaloniaFact]
    public async Task ARestoredBackup_IsNotOverwrittenByWhatTheDeckStillShows()
    {
        var main = Open();
        main.Canvas.Keys[3].AssignedAction = DeckActionType.MediaNext;
        main.Canvas.SaveCurrentStateToActiveProfile();
        main.Settings.Backups.BackUpNow();
        var backup = main.Settings.Backups.Items[0];

        main.Canvas.Keys[3].AssignedAction = DeckActionType.MediaStop;
        main.Canvas.SaveCurrentStateToActiveProfile();
        await main.Settings.Backups.RestoreAsync(backup);
        DeckRig.Pump();

        Assert.Equal(DeckActionType.MediaNext, Saved("Work").Pages[0].Keys[3].Action);
        Assert.Equal(DeckActionType.MediaNext, main.Canvas.Keys[3].AssignedAction);
    }
}
