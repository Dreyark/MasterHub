using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Razer;
using MasterHub.Core.Wooting;

namespace MasterHub.Core.Tests.Integrations;

/// <summary>Teams without Teams, and what the Razer and Wooting drivers send and read, without a mouse or a keyboard.</summary>
public class TeamsAndDeviceTests
{
    [Fact]
    public async Task ATeamsKey_ChangesItsState_OnlyWhenTheShortcutWasSent()
    {
        var sent = new List<TeamsShortcutType>();
        bool open = true;
        using var teams = new TeamsService(shortcut => { sent.Add(shortcut); return Task.FromResult(open); }, () => open);

        Assert.True(teams.IsTeamsRunning);
        Assert.True(await teams.ToggleMuteAsync());
        Assert.True(await teams.ToggleRaiseHandAsync());
        Assert.True(teams.IsMuted && teams.IsHandRaised);
        Assert.True(await teams.LeaveMeetingAsync());
        Assert.False(teams.IsHandRaised);
        Assert.Equal(new[] { TeamsShortcutType.Mute, TeamsShortcutType.RaiseHand, TeamsShortcutType.LeaveMeeting }, sent);

        open = false;   // Teams was closed
        Assert.False(await teams.ToggleMuteAsync());
        Assert.True(teams.IsMuted);
        Assert.False(teams.CheckIfTeamsRunning());
    }

    [Fact]
    public void ARazerReport_HasItsPlacesAndItsChecksum()
    {
        byte[] report = RazerProtocol.CreateReport(0x04, 0x05, 0x01, 0x03, 0x20, 0x03, 0x20, 0x00, 0x00);

        Assert.Equal(91, report.Length);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x1F, 0, 0, 0, 7, 0x04, 0x05, 0x01, 0x03, 0x20, 0x03, 0x20 }, report[..14]);
        Assert.Equal(7 ^ 0x04 ^ 0x05 ^ 0x01 ^ 0x03 ^ 0x20 ^ 0x03 ^ 0x20, report[89]);
        Assert.Equal(0, report[90]);
    }

    [Theory]
    [InlineData(0x1310, "Wooting 60HE (ARM)")]
    [InlineData(0x1312, "Wooting 60HE (ARM)")]   // the last digit is the mode of the keyboard
    [InlineData(0x9990, "Wooting Keyboard (PID: 0x9990)")]
    public void AWootingKeyboard_IsNamedByItsId(int pid, string name) => Assert.Equal(name, WootingService.ModelName((ushort)pid));
}
