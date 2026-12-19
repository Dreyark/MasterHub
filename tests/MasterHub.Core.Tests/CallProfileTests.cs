using MasterHub.Core.Profiles;

namespace MasterHub.Core.Tests;

public class CallProfileTests
{
    private sealed class FakeCalls
    {
        public List<string> Apps = new();
    }

    private static (SmartProfileService Service, FakeCalls Calls, List<string> Asked) Create()
    {
        var calls = new FakeCalls();
        var service = new SmartProfileService(() => calls.Apps) { FallbackProfileId = "home" };
        service.UpdateRules(new[] { new SmartProfileRule { ProcessName = "mh-test-game", ProfileId = "game" } });
        service.Stop();   // the test drives the decisions itself: no hooks, no timers
        var asked = new List<string>();
        service.AutoSwitchProfileRequested += asked.Add;
        service.CallProfileId = "call";
        return (service, calls, asked);
    }

    [Fact]
    public void ACall_WinsOverTheApps_AndTheDeckReturnsAfterwards()
    {
        var (service, calls, asked) = Create();
        using var _ = service;

        calls.Apps = new() { "Zoom" };
        service.CheckCall();
        service.CheckCall();                                   // still the same call
        service.ApplyForeground("mh-test-game", "Game");       // the game comes to the front during the call
        Assert.Equal(new[] { "call" }, asked);

        calls.Apps.Clear();
        service.CheckCall();
        Assert.Equal(new[] { "call", "game" }, asked);         // the window in front decides

        service.ApplyForeground("notepad", "Untitled");
        Assert.Equal("home", asked[^1]);                       // and leaving it goes back to the manual pick
    }

    [Fact]
    public void AProgramThatIsNoCall_ChangesNothing_AndNoCallProfileMeansNoSwitch()
    {
        var (service, calls, asked) = Create();
        using var _ = service;

        calls.Apps = new() { "obs64" };
        service.CheckCall();
        service.CallProfileId = "";
        calls.Apps = new() { "Discord" };
        service.CheckCall();

        Assert.Empty(asked);
    }
}
