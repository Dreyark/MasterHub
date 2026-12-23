using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Actions;
using MasterHub.Core.Dialogs;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Packages;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>T-09 on the Profiles page: .mhdeck export, and an import that shows what can run a program before anything is saved.</summary>
public sealed class PackageImportUiTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mh_pkg_ui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private sealed class Plain : ISecretProtectionService
    {
        public bool IsProtected(string? value) => false;
        public string? Protect(string? plainText) => plainText;
        public string? Unprotect(string? cipherText) => cipherText;
    }

    private (ProfileService Profiles, ProfilesPageViewModel Page, ConfirmDialogService Confirm) Machine(string name)
    {
        string dir = Path.Combine(_root, name);
        var profiles = new ProfileService(dir, new Plain());
        var confirm = new ConfirmDialogService();
        var page = new ProfilesPageViewModel(profiles, confirm, packages: new ProfilePackageService(profiles, new MediaStore(dir)));
        return (profiles, page, confirm);
    }

    private static void Pump() => global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    /// <summary>Lets the window work until the import is done.</summary>
    private static void Finish(Task import)
    {
        Assert.True(DeckRig.PumpUntil(() => import.IsCompleted), "the import did not finish");
        import.GetAwaiter().GetResult();
    }

    private string ExportRiskyPackage()
    {
        var a = Machine("a");
        var profile = a.Profiles.CreateProfile("Tools", setAsActive: false);
        profile.Keys = new List<KeyAssignmentModel> { new() { Index = 0, Action = DeckActionType.OpenApplication, ActionParameter = @"C:\Tools\x.exe" } };
        a.Profiles.SaveProfile(profile);
        a.Page.RefreshProfiles();

        string package = Path.Combine(_root, "tools.mhdeck");
        a.Page.ExportProfile(a.Page.Profiles.Single(p => p.Id == profile.Id), package);
        Assert.True(File.Exists(package));
        return package;
    }

    [AvaloniaFact]
    public void ImportWithPrograms_AsksFirst_AndCancelSavesNothing()
    {
        string package = ExportRiskyPackage();
        var b = Machine("b");
        int before = b.Profiles.GetAllProfiles().Count;

        var import = b.Page.ImportProfileAsync(package);
        Assert.NotNull(b.Confirm.Current);                       // the list of programs is shown
        Assert.Contains("x.exe", b.Confirm.Current!.Message);

        b.Confirm.Cancel();
        Pump();
        Finish(import);

        Assert.Equal(before, b.Profiles.GetAllProfiles().Count);
        Assert.False(b.Page.StatusIsError);
    }

    [AvaloniaFact]
    public void ImportWithPrograms_AfterConfirming_IsSavedUnderANewId()
    {
        string package = ExportRiskyPackage();
        var b = Machine("b");

        var import = b.Page.ImportProfileAsync(package);
        b.Confirm.Accept();
        Pump();
        Finish(import);

        Assert.Contains(b.Profiles.GetAllProfiles(), p => p.Name.StartsWith("Tools"));
        Assert.Equal(2, b.Profiles.GetAllProfiles().Count);
    }

    [AvaloniaFact]
    public void WithAPreview_NothingIsSaved_UntilItIsKept()
    {
        string package = ExportRiskyPackage();
        var b = Machine("b");
        ProfileModel? shown = null;
        b.Page.PreviewOnDeck = () => draft => shown = b.Profiles.BeginDraft(draft, MasterHub.Core.Profiles.Draft.DraftMode.Preview);
        int before = b.Profiles.GetAllProfiles().Count;

        var import = b.Page.ImportProfileAsync(package);
        b.Confirm.Accept();
        Pump();
        Finish(import);

        Assert.NotNull(shown);
        Assert.Equal(DeckActionType.OpenApplication, shown!.Keys[0].Action);
        Assert.Equal(15, shown.Keys.Count);
        Assert.Equal(before, b.Profiles.GetAllProfiles().Count);
        Assert.Contains("Tools", b.Page.StatusMessage);

        b.Profiles.KeepDraft();
        b.Page.EndImportPreview();

        Assert.Equal(before + 1, b.Profiles.GetAllProfiles().Count);
        Assert.Equal("", b.Page.StatusMessage);
    }

    [AvaloniaFact]
    public void AThrownAwayPreview_LeavesTheProfilesAsTheyWere()
    {
        string package = ExportRiskyPackage();
        var b = Machine("b");
        b.Page.PreviewOnDeck = () => draft => b.Profiles.BeginDraft(draft, MasterHub.Core.Profiles.Draft.DraftMode.Preview);
        string active = b.Profiles.GetActiveProfile().Id;
        int before = b.Profiles.GetAllProfiles().Count;

        var import = b.Page.ImportProfileAsync(package);
        b.Confirm.Accept();
        Pump();
        Finish(import);
        b.Profiles.DiscardDraft();

        Assert.Equal(before, b.Profiles.GetAllProfiles().Count);
        Assert.Equal(active, b.Profiles.GetActiveProfile().Id);
    }

    [AvaloniaFact]
    public void WhenAPreviewCannotBeShown_TheProfileIsSaved()
    {
        string package = ExportRiskyPackage();
        var b = Machine("b");
        b.Page.PreviewOnDeck = () => null;   // the tour is open

        var import = b.Page.ImportProfileAsync(package);
        b.Confirm.Accept();
        Pump();
        Finish(import);

        Assert.Equal(2, b.Profiles.GetAllProfiles().Count);
    }

    /// <summary>The official app's file with one key that starts a program.</summary>
    private string OfficialFile()
    {
        string path = Path.Combine(_root, "x_profile_Tools.mhz");
        Directory.CreateDirectory(_root);
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("profile.json").Open());
        writer.Write("{\"keypad\":{\"a\":[[{\"id\":0,\"btnFunc\":\"app-files\",\"appFilePath\":\"C:\\\\Tools\\\\x.exe\"}]]}}");
        return path;
    }

    [AvaloniaTheory]
    [InlineData(".json", false)]
    [InlineData(".json", true)]
    [InlineData(".mhz", false)]
    [InlineData(".mhz", true)]
    public void EveryKindOfFile_AsksBeforeAProfileThatCanRunPrograms_IsSaved(string kind, bool allow)
    {
        string file;
        if (kind == ".mhz") file = OfficialFile();
        else
        {
            var a = Machine("a");
            var profile = a.Profiles.CreateProfile("Tools", setAsActive: false);
            profile.Knobs = new List<KnobAssignmentModel> { new() { Index = 0, PressAction = DeckActionType.OpenApplication, PressActionParameter = @"C:\Tools\x.exe" } };
            a.Profiles.SaveProfile(profile);
            file = Path.Combine(_root, "tools.json");
            a.Profiles.ExportProfileToFile(profile.Id, file);
        }
        var b = Machine("b");
        int before = b.Profiles.GetAllProfiles().Count;

        var import = b.Page.ImportProfileAsync(file);
        Assert.NotNull(b.Confirm.Current);
        Assert.Contains("x.exe", b.Confirm.Current!.Message);
        Assert.Equal(before, b.Profiles.GetAllProfiles().Count);

        if (allow) b.Confirm.Accept(); else b.Confirm.Cancel();
        Pump();
        Finish(import);

        Assert.False(b.Page.StatusIsError, b.Page.StatusMessage);
        Assert.Equal(before + (allow ? 1 : 0), b.Profiles.GetAllProfiles().Count);
    }

    [AvaloniaFact]
    public void BrokenPackage_ShowsAnError_NotACrash()
    {
        string bad = Path.Combine(_root, "bad.mhdeck");
        Directory.CreateDirectory(_root);
        File.WriteAllText(bad, "not a zip");
        var b = Machine("b");

        Finish(b.Page.ImportProfileAsync(bad));

        Assert.True(b.Page.StatusIsError);
        Assert.False(string.IsNullOrWhiteSpace(b.Page.StatusMessage));
    }
}
