using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MasterHub.Avalonia.Services;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.Views.Controls;
using MasterHub.Core.Devices;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;

namespace MasterHub.UiTests;

/// <summary>T-35 #7: the banner of a module that does not answer has a button that restarts it.</summary>
public sealed class ModuleRestartUiTests : IDisposable
{
    private const string Keys = "15-Keypad";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_restart_" + Guid.NewGuid().ToString("N"));
    private readonly IMasterHubDeviceService _service;
    private readonly LiveProxy<IMasterHubDeviceService> _deck;
    private readonly NoticeCenter _notices = new();
    private readonly MainViewModel _main;

    public ModuleRestartUiTests()
    {
        (_service, _deck) = LiveProxy<IMasterHubDeviceService>.Create();
        _main = StudioShotTests.BuildMain(_dir, NavigationPage.Studio, _service);
        _main.Canvas.Notices = _notices;
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string Say(string key) => string.Format(LocalizationService.Instance.GetString(key, "?"), Keys);

    private void Silent(params string[] names)
    {
        _deck.Values["UnresponsiveModules"] = names;
        _deck.Raise("DevicesUpdated");
        Dispatcher.UIThread.RunJobs();
    }

    private void Restarts(ModuleRestartResult result) => _deck.Values["RestartModuleAsync"] = Task.FromResult(result);

    private int Asked => _deck.Log("RestartModuleAsync").Count;

    [AvaloniaFact]
    public void TheBanner_HasAButton_AndGoesAwayWithTheProblem()
    {
        Silent(Keys);
        var notice = Assert.Single(_notices.Current);
        Assert.Equal(Say("Notice_ModuleSilent"), notice.Text);
        Assert.Equal(Say("Diag_Restart"), notice.Button!.Label);
        Silent(Keys);
        Assert.Single(_notices.Current);
        Assert.Equal(0, Asked);   // never without a click

        using var banner = new NoticeBannerViewModel(_notices, startTimer: false);
        Assert.True(banner.Items[0].HasButton);
        Shot.Render(new NoticeBannerView { DataContext = banner }, "notice_restart_module", 420, 180);

        Silent();
        Assert.Empty(_notices.Current);
    }

    [AvaloniaFact]
    public void ABannerTheUserClosed_StaysClosed_UntilTheModuleAnsweredInBetween()
    {
        Silent(Keys);
        _notices.DismissAll();
        Silent(Keys);
        Assert.Empty(_notices.Current);
        Silent();
        Silent(Keys);
        Assert.Single(_notices.Current);
    }

    [AvaloniaTheory]
    [InlineData(ModuleRestartResult.Declined, "Notice_ModuleRestartDeclined", NoticeLevel.Warning)]
    [InlineData(ModuleRestartResult.Failed, "Notice_ModuleRestartFailed", NoticeLevel.Error)]
    public void WithoutARestart_TheButtonStays_AndTheReasonIsTold(ModuleRestartResult result, string text, NoticeLevel level)
    {
        Silent(Keys);
        Restarts(result);
        _notices.Current[0].Button!.Run();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { $"RestartModuleAsync({Keys})" }, _deck.Log("RestartModuleAsync"));
        Assert.Equal(new[] { Say("Notice_ModuleSilent"), Say(text) }, _notices.Current.Select(n => n.Text));
        Assert.Equal(level, _notices.Current[1].Level);
        Assert.NotNull(_notices.Current[0].Button);
    }

    [AvaloniaFact]
    public void ARestartThatHelped_LeavesOnlyTheGoodNews()
    {
        Silent(Keys);
        Restarts(ModuleRestartResult.Answers);
        _deck.Values["UnresponsiveModules"] = Array.Empty<string>();
        _notices.Current[0].Button!.Run();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Say("Notice_ModuleRestarted"), Assert.Single(_notices.Current).Text);
    }

    [AvaloniaFact]
    public void ARestartThatDidNotHelp_IsToldInOneBanner_ThatAlsoGoesAwayWithTheProblem()
    {
        Silent(Keys);
        Restarts(ModuleRestartResult.StillSilent);
        _notices.Current[0].Button!.Run();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Say("Notice_ModuleStillSilent"), Assert.Single(_notices.Current).Text);
        Silent(Keys);
        Assert.Single(_notices.Current);
        Silent();
        Assert.Empty(_notices.Current);
    }

    [AvaloniaFact]
    public async Task WhileWindowsAsks_ASecondClickDoesNothing_AndTheBannerDoesNotFlicker()
    {
        Silent(Keys);
        var open = new TaskCompletionSource<ModuleRestartResult>();
        _deck.Values["RestartModuleAsync"] = open.Task;
        var first = _main.RestartModuleAsync(Keys);
        await _main.RestartModuleAsync(Keys);

        Assert.Equal(1, Asked);
        Silent();       // the module is gone from Windows for a moment
        Silent(Keys);
        Assert.Equal(new[] { Say("Notice_ModuleSilent"), Say("Notice_ModuleRestarting") }, _notices.Current.Select(n => n.Text));

        open.SetResult(ModuleRestartResult.Declined);
        await first;
        Restarts(ModuleRestartResult.Declined);
        await _main.RestartModuleAsync(Keys);
        Assert.Equal(2, Asked);
    }
}
