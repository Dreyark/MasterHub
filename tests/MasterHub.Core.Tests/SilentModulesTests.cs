using MasterHub.Core.Devices;

namespace MasterHub.Core.Tests;

/// <summary>T-34 #13: a module that is plugged in but does not answer is named to the user and not asked every two seconds.</summary>
public class SilentModulesTests
{
    private DateTimeOffset _now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private readonly SilentModules _silent;

    public SilentModulesTests() => _silent = new SilentModules(() => _now);

    [Fact]
    public void ASilentModule_IsLeftAloneForAWhile_ThenAskedAgain()
    {
        Assert.True(_silent.MayTry("A"));
        _silent.Add("A", "15-Keypad");

        Assert.False(_silent.MayTry("A"));
        Assert.True(_silent.MayTry("B"));
        _now += SilentModules.Pause;
        Assert.True(_silent.MayTry("A"));
        Assert.Equal(new[] { "15-Keypad" }, _silent.Names);   // still named until it answers
    }

    [Fact]
    public void TakenOffAndPutBack_ItIsAskedAtOnce()
    {
        _silent.Add("A", "Dial IPS");
        Assert.False(_silent.KeepOnly(new[] { "a", "B" }));
        Assert.True(_silent.KeepOnly(new[] { "B" }));
        Assert.Empty(_silent.Names);
        Assert.True(_silent.MayTry("A"));
    }

    [Fact]
    public void AModuleThatAnswers_IsForgotten()
    {
        _silent.Add("A", "Dial IPS");
        _silent.Remove("A");
        Assert.Empty(_silent.Names);
    }

    [Theory]
    [InlineData(true, false, false, DeckLinkPhase.Connected)]
    [InlineData(true, false, true, DeckLinkPhase.Unresponsive)]   // the rest of the deck works, this module needs a hand
    [InlineData(false, false, true, DeckLinkPhase.Unresponsive)]
    [InlineData(false, true, false, DeckLinkPhase.Paused)]
    [InlineData(true, true, true, DeckLinkPhase.Paused)]
    public void TheTitleBar_SaysWhatIsWrong(bool connected, bool paused, bool silent, DeckLinkPhase expected) =>
        Assert.Equal(expected, new DeckLinkStatus(now: () => _now).Evaluate(connected, paused, silent));
}
