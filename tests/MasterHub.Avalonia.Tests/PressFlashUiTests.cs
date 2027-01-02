using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;

namespace MasterHub.UiTests;

/// <summary>T-34 #18: when a pressed key lights up, and in which colour.</summary>
public sealed class PressFlashUiTests : IDisposable
{
    private readonly DeckRig _rig = new();

    public void Dispose() => _rig.Dispose();

    private List<string> Press(int key)
    {
        _rig.Deck.Clear();
        _rig.Deck.Raise("KeyStateChanged", key, true);
        _rig.Deck.Raise("KeyStateChanged", key, false);
        return _rig.Deck.Log("FlashKey");
    }

    private void SwitchOn()
    {
        var settings = _rig.Profiles.GetAppSettings();
        settings.FlashPressedKeys = true;
        _rig.Profiles.SaveAppSettings(settings);
    }

    [AvaloniaFact]
    public void ItIsOff_UntilTheUserWantsIt()
    {
        _rig.Canvas.Keys[2].CustomTitle = "Two";
        Assert.Empty(Press(2));
        SwitchOn();
        Assert.Single(Press(2));
    }

    [AvaloniaFact]
    public void TheColour_IsALighterShadeOfTheKey()
    {
        SwitchOn();
        var key = _rig.Canvas.Keys[2];
        key.CustomTitle = "Two";
        key.BackgroundColorHex = "#640000";
        Assert.Equal(new[] { "FlashKey(2, 162, 102, 102)" }, Press(2));
        key.BackgroundColorHex = "#000000";
        Assert.Equal(new[] { "FlashKey(2, 102, 102, 102)" }, Press(2));
    }

    [AvaloniaFact]
    public void AnEmptyKey_StaysDark()
    {
        SwitchOn();
        Assert.Empty(Press(4));
        _rig.Canvas.Keys[4].AssignedAction = DeckActionType.MediaNext;
        Assert.Single(Press(4));
    }
}
