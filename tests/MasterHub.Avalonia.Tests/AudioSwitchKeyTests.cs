using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Localization;

namespace MasterHub.UiTests;

/// <summary>T-16 in the Studio: the key's parameter, texts and inspector (no real audio devices involved).</summary>
public class AudioSwitchKeyTests
{
    private static KeyItemViewModel NewKey() => new() { Index = 0, AssignedAction = DeckActionType.AudioOutputSwitch };

    [AvaloniaFact]
    public void FreshKey_AsksForTwoDevices()
    {
        var key = NewKey();

        Assert.True(key.IsAudioSwitchAction);
        Assert.False(AudioSwitchParameter.Parse(key.ActionParameter).IsComplete);
        Assert.Equal(LocalizationService.Instance.GetString("Sub_AudioSwitchSetup"), key.CustomSubtitle);
    }

    [AvaloniaFact]
    public void PickingDevices_BuildsTheParameter_AndTheSubtitleShowsBothNames()
    {
        var key = NewKey();

        key.AudioSwitchDeviceA = new AudioDeviceOption("id-a", "2 - Speakers (Realtek)");
        key.AudioSwitchDeviceB = new AudioDeviceOption("id-b", "Headphones (USB)");

        var p = AudioSwitchParameter.Parse(key.ActionParameter);
        Assert.True(p.IsComplete);
        Assert.Equal("id-a", p.A.Id);
        Assert.Equal("Headphones (USB)", p.B.Name);
        Assert.Contains("⇄", key.CustomSubtitle);
        Assert.Contains("Speakers", key.CustomSubtitle);   // the Windows number is not shown
        Assert.DoesNotContain("2 -", key.CustomSubtitle);
    }

    [AvaloniaFact]
    public void ChangingTheKind_ForgetsTheDevices_AndRetitlesTheKey()
    {
        var key = NewKey();
        key.AudioSwitchDeviceA = new AudioDeviceOption("a", "Speakers");
        key.AudioSwitchDeviceB = new AudioDeviceOption("b", "Headphones");
        Assert.Equal(LocalizationService.Instance.GetString("Deck_AudioOutput"), key.CustomTitle);

        key.AudioSwitchCapture = true;

        Assert.True(AudioSwitchParameter.Parse(key.ActionParameter).Capture);
        Assert.False(AudioSwitchParameter.Parse(key.ActionParameter).IsComplete);
        Assert.Equal(LocalizationService.Instance.GetString("Deck_AudioInput"), key.CustomTitle);
    }

    [AvaloniaFact]
    public void ATitleTheUserTyped_IsNeverOverwritten()
    {
        var key = NewKey();
        key.CustomTitle = "My sound";

        key.AudioSwitchDeviceA = new AudioDeviceOption("a", "Speakers");
        key.AudioSwitchCapture = true;

        Assert.Equal("My sound", key.CustomTitle);
    }

    private static AudioDeviceInfo[] Devices(string now) =>
        [.. new[] { "Speakers", "Headphones", "Monitor" }.Select(name => new AudioDeviceInfo(name, name, false, name == now))];

    [AvaloniaFact]
    public void TheKey_ShowsTheDeviceWindowsUses_AlsoWhenItWasChangedElsewhere()
    {
        var (service, windows) = LiveProxy<IAudioDeviceService>.Create();
        windows.Values["GetAllDevices"] = Devices("Speakers");
        using var rig = new DeckRig(audioDevices: service);
        string both = new AudioSwitchParameter(false, new("Speakers", "Speakers"), new("Headphones", "Headphones")).Format();
        var model = new Core.Profiles.KeyAssignmentModel { Action = DeckActionType.AudioOutputSwitch, ActionParameter = both, CustomSubtitle = "Headphones ⇄ Speakers" };
        rig.Pick(rig.Save("Sound", new[] { model }));

        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).IsActiveToggleState), "the first device is the one in use");
        Assert.Equal("Speakers ⇄ Headphones", rig.Key(0).DisplaySubtitle);
        Assert.Equal("Speakers ⇄ Headphones", rig.Key(0).GetEffectiveSubtitle());

        windows.Values["GetAllDevices"] = Devices("Headphones");
        windows.Raise("DefaultDeviceChanged");
        Assert.True(DeckRig.PumpUntil(() => !rig.Key(0).IsActiveToggleState), "changed in Windows");
        Assert.Equal("Headphones ⇄ Speakers", rig.Key(0).DisplaySubtitle);

        windows.Values["GetAllDevices"] = Devices("Monitor");   // neither of the two: the press goes to the first
        windows.Values["SetDefault"] = true;
        rig.Down(0);
        Assert.True(DeckRig.PumpUntil(() => windows.Log("SetDefault").Count == 1));
        Assert.StartsWith("SetDefault(Speakers", windows.Log("SetDefault")[0]);
        Assert.False(rig.Key(0).IsActiveToggleState);   // Windows still says "Monitor"
    }

    [AvaloniaFact]
    public void ASwitchThatDidNotWork_MarksTheKey()
    {
        var (service, windows) = LiveProxy<IAudioDeviceService>.Create();
        windows.Values["GetAllDevices"] = Devices("Speakers");   // SetDefault answers "no"
        using var rig = new DeckRig(audioDevices: service);
        string both = new AudioSwitchParameter(false, new("Speakers", "Speakers"), new("Headphones", "Headphones")).Format();
        string gone = new AudioSwitchParameter(false, new("Old", "Old"), new("Older", "Older")).Format();
        rig.Pick(rig.Save("Sound", new[]
        {
            new Core.Profiles.KeyAssignmentModel { Action = DeckActionType.AudioOutputSwitch, ActionParameter = both },
            new Core.Profiles.KeyAssignmentModel { Action = DeckActionType.AudioOutputSwitch, ActionParameter = gone }
        }));

        rig.Down(0);
        rig.Down(1);

        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LastActionFailed && rig.Key(1).LastActionFailed), "no failure mark");
        Assert.Single(windows.Log("SetDefault"));
        Assert.True(rig.Key(0).IsActiveToggleState);
    }

    [AvaloniaFact]
    public void Inspector_Section_Renders()
    {
        var key = NewKey();
        key.AudioSwitchDeviceA = new AudioDeviceOption("a", "Speakers (Realtek)");
        Assert.True(File.Exists(Shot.Render(new KeyAudioSwitchSettingsView { DataContext = key }, "inspector_audio_switch", 340, 420)));
    }
}
