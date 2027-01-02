using System.Text.Json;
using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.HomeAssistant;

namespace MasterHub.UiTests;

/// <summary>A fader, a knob and a roller on a device of Home Assistant. No server is involved.</summary>
public sealed class HomeAssistantLevelUiTests
{
    private static DeckRig Home(string state)
    {
        var rig = new DeckRig();
        var device = JsonSerializer.Deserialize<HomeAssistantEntityModel>(state)!;
        rig.Home.Values["IsConnected"] = true;
        rig.Home.Values["Entities"] = new[] { device };
        rig.Home.Values["GetEntity"] = device;
        rig.Home.Values["GetEntityStateAsync"] = Task.FromResult<HomeAssistantEntityModel?>(device);
        rig.Home.Values["CallServiceAsync"] = Task.FromResult(true);
        rig.Home.Values["SetLightBrightnessAsync"] = Task.FromResult(true);
        return rig;
    }

    private static List<string> Services(DeckRig rig)
    {
        lock (rig.Home.Calls)
            return rig.Home.Calls.Where(c => c.Name == "CallServiceAsync").Select(c => $"{c.Args[0]}.{c.Args[1]} {JsonSerializer.Serialize(c.Args[3])}").ToList();
    }

    [AvaloniaFact]
    public void AFader_SendsTheLastPosition_NotEveryStepOnTheWay()
    {
        using var rig = Home("""{"entity_id":"media_player.tv","state":"playing","attributes":{"volume_level":0.3}}""");
        rig.Canvas.Sliders[1].SetTarget(AudioTargetType.HomeAssistantLight, "media_player.tv", "TV");

        for (int percent = 10; percent <= 60; percent++) rig.Canvas.OnSliderValueChanged(1, 0, percent);

        Assert.True(DeckRig.PumpUntil(() => Services(rig).LastOrDefault()?.EndsWith("\"volume_level\":0.6}") == true), string.Join('|', Services(rig)));
        Assert.InRange(Services(rig).Count, 1, 5);
        Assert.Empty(rig.Canvas.Notices.Current);
    }

    [AvaloniaFact]
    public void AKnob_TurnsTheDeviceItNames_AndWithoutANameTheFirstLight()
    {
        using var rig = Home("""{"entity_id":"light.desk","state":"on","attributes":{"brightness":100}}""");
        var knob = rig.Canvas.Knobs[0];
        knob.RotateAction = RollerActionType.HomeAssistantLightBrightness;
        Assert.True(knob.IsSourceAction);

        rig.Canvas.OnKnobRotated(0, 2);
        Assert.True(DeckRig.PumpUntil(() => rig.Home.Log("SetLightBrightnessAsync").SequenceEqual(["SetLightBrightnessAsync(light.desk, 130)"])));

        knob.RotateModes = "light.sofa";
        rig.Canvas.OnKnobRotated(0, 1);
        Assert.True(DeckRig.PumpUntil(() => rig.Home.Log("SetLightBrightnessAsync").LastOrDefault() == "SetLightBrightnessAsync(light.sofa, 115)"));

        knob.RotateAction = RollerActionType.ObsSourceVolume;
        Assert.Equal("", knob.RotateModes);   // a light is no source of a mixer
        knob.RotateAction = RollerActionType.StreamlabsSourceVolume;
        knob.RotateModes = "Mic";
        knob.RotateAction = RollerActionType.ObsSourceVolume;
        Assert.Equal("Mic", knob.RotateModes);
        knob.RotateAction = RollerActionType.HomeAssistantLightBrightness;
        Shot.Render(new MasterHub.Avalonia.Views.Inspector.KnobInspectorView { DataContext = knob }, "knob_home", 360, 620);
    }

    [AvaloniaFact]
    public void ADeviceWithoutALevel_IsNamedInANotice_Once()
    {
        using var rig = Home("""{"entity_id":"switch.pump","state":"on","attributes":{}}""");
        rig.Canvas.Rollers[1].AssignedAction = RollerActionType.HomeAssistantLightBrightness;
        rig.Canvas.Rollers[1].Parameter = "switch.pump";

        for (int i = 0; i < 20; i++) rig.Canvas.OnRollerRotated(1, 1);

        Assert.True(DeckRig.PumpUntil(() => rig.Canvas.Notices.Current.Count > 0));
        Assert.Contains("switch.pump", Assert.Single(rig.Canvas.Notices.Current).Text);
        Assert.Empty(Services(rig));
    }
}
