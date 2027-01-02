using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;
using MasterHub.Core.Profiles;
using MasterHub.Avalonia.ViewModels;
using Xunit;

namespace MasterHub.UiTests;

/// <summary>Keys for the Razer mouse and the Wooting keyboard: away from the window, in order, and a failure is shown.</summary>
public class PeripheralKeyTests
{
    private static void Press(DeckRig rig, DeckActionType action, string parameter = "")
    {
        rig.Pick(rig.Save("Mouse", [new KeyAssignmentModel { Action = action, ActionParameter = parameter }]));
        rig.Down(0);
        rig.Up(0);
    }

    [AvaloniaFact]
    public void AKey_ThatTheMouseTakes_IsNotMarked()
    {
        using var rig = new DeckRig();
        rig.Razer.Values["SetDpi"] = true;
        Press(rig, DeckActionType.RazerDpiCycle, "1200");

        Assert.True(DeckRig.PumpUntil(() => rig.Razer.Log("SetDpi").Count == 1));
        Assert.Equal(["SetDpi(1200)"], rig.Razer.Log("SetDpi"));
        DeckRig.Pump();
        Assert.False(rig.Key(0).LastActionFailed);
    }

    [AvaloniaTheory]
    [InlineData(DeckActionType.RazerPollingRate8000, "Msg_RazerRefused")]
    [InlineData(DeckActionType.WootingProfile2, "Msg_WootingRefused")]
    [InlineData(DeckActionType.RazerProfile1, "Msg_RazerNoProfiles")]   // an old profile still has it
    public void AKey_ThatDidNothing_SaysWhy(DeckActionType action, string reason)
    {
        using var rig = new DeckRig();
        Press(rig, action);

        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LastActionFailed));
        Assert.Equal(LocalizationService.Instance.GetString(reason), rig.Key(0).LastActionError);
        Assert.NotEqual(reason, rig.Key(0).LastActionError);
    }

    [AvaloniaFact]
    public void ARoller_TurnsInOrder()
    {
        using var rig = new DeckRig();
        rig.Canvas.Rollers[0].AssignedAction = RollerActionType.RazerDpiCycle;
        rig.Canvas.Rollers[1].AssignedAction = RollerActionType.WootingProfileCycle;

        foreach (int turn in new[] { 1, 1, -1, 1, -1 }) rig.Canvas.OnRollerRotated(0, turn);
        rig.Canvas.OnRollerRotated(1, -1);

        Assert.True(DeckRig.PumpUntil(() => rig.Wooting.Log("CycleProfile").Count == 1));
        Assert.Equal(["CycleDpi(1)", "CycleDpi(1)", "CycleDpi(-1)", "CycleDpi(1)", "CycleDpi(-1)"], rig.Razer.Log("CycleDpi"));
        Assert.Equal(["CycleProfile(-1)"], rig.Wooting.Log("CycleProfile"));
    }

    [AvaloniaFact]
    public void ChoosingTheBattery_BringsLimitsThatFit_ButKeepsOwnOnes()
    {
        var key = new KeyItemViewModel { Index = 0, AssignedAction = DeckActionType.LiveValue };
        LiveSourceOption battery = key.LiveEditor.Sources.First(s => s.Kind == LiveValueSourceKind.MouseBattery);
        key.LiveEditor.SelectedSource = battery;

        Assert.Equal((20, 10, 100, WorseWhen.Lower), (key.LiveSettings.WarnAt, key.LiveSettings.AlertAt, key.LiveSettings.Maximum, key.LiveSettings.Worse));

        var own = new KeyItemViewModel { Index = 1, AssignedAction = DeckActionType.LiveValue };
        own.LiveEditor.WarnAtText = "35";
        own.LiveEditor.SelectedSource = battery;
        Assert.Equal((35, null), (own.LiveSettings.WarnAt, own.LiveSettings.AlertAt));
    }
}
