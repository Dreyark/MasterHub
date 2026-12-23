using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Avalonia.Views.Pages;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Check;
using MasterHub.Core.Security;

namespace MasterHub.UiTests;

/// <summary>T-34 #9 on the Profiles page: "Check" lists what the profile points at that this PC lacks.</summary>
public sealed class ProfileCheckUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_check_ui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static Task<IProfileCheckEnvironment> EmptyPc() =>
        Task.FromResult<IProfileCheckEnvironment>(new SystemProfileCheckEnvironment(Array.Empty<string>(), _ => false));

    private ProfilesPageViewModel Create(out ProfileModel profile)
    {
        var service = new ProfileService(_dir, new SecretProtectionService());
        profile = service.GetActiveProfile();
        profile.Keys[0].Action = DeckActionType.OpenApplication;
        profile.Keys[0].ActionParameter = Path.Combine(_dir, "nowhere", "tool.exe");
        profile.Keys[1].Action = DeckActionType.OpenFile;
        profile.Keys[1].ActionParameter = Path.Combine(_dir, "nowhere", "notes.txt");
        service.SaveProfile(profile);
        return new ProfilesPageViewModel(service) { CheckEnvironmentFactory = EmptyPc };
    }

    [AvaloniaFact]
    public async Task Check_ShowsAMark_ForEveryMissingThing()
    {
        var page = Create(out _);
        var item = page.Profiles.First(p => p.IsActive);

        await page.CheckProfileCommand.ExecuteAsync(item);

        Assert.True(page.IsCheckVisible);
        Assert.True(page.HasCheckFindings);
        Assert.Equal(2, page.CheckFindings.Count);
        Assert.Contains("2", page.CheckTitle);

        page.CloseCheckCommand.Execute(null);
        Assert.False(page.IsCheckVisible);
    }

    private sealed class SlowPc(ManualResetEventSlim answer) : IProfileCheckEnvironment
    {
        public bool FileExists(string path) { answer.Wait(TimeSpan.FromSeconds(5)); return false; }
        public bool DirectoryExists(string path) => false;
        public bool BareNameResolves(string name) => false;
        public IReadOnlyList<MasterHub.Core.Audio.AudioDeviceInfo>? AudioDevices => null;
        public IReadOnlyCollection<string>? ObsScenes => null;
        public IReadOnlyCollection<string>? HomeAssistantEntities => null;
        public IReadOnlyCollection<string>? InstalledPlugins => null;
    }

    /// <summary>A file on a network drive that does not answer: the lookup takes long, the window goes on working.</summary>
    [AvaloniaFact]
    public void ASlowLookup_DoesNotBlockTheWindow()
    {
        var page = Create(out var profile);
        using var answer = new ManualResetEventSlim();
        page.CheckEnvironmentFactory = () => Task.FromResult<IProfileCheckEnvironment>(new SlowPc(answer));

        var check = page.RunCheckAsync(profile);     // came back although nothing has answered yet
        Assert.False(check.IsCompleted);
        Assert.False(page.IsCheckVisible);
        answer.Set();

        Assert.True(DeckRig.PumpUntil(() => check.IsCompleted));
        Assert.True(page.IsCheckVisible);
        Assert.Equal(2, page.CheckFindings.Count);
    }

    [AvaloniaFact]
    public async Task TheCheckCard_Renders()
    {
        var page = Create(out var profile);
        await page.RunCheckAsync(profile);

        string path = Shot.Render(new ProfileCheckCardView { DataContext = page }, "profile_check_card", 640, 260);
        Assert.True(new FileInfo(path).Length > 2000);
    }
}
