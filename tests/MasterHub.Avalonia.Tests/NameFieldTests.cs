using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using MasterHub.Avalonia.Views.Controls;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations;

namespace MasterHub.UiTests;

/// <summary>Fields whose name can be chosen from what a connected program knows.</summary>
public sealed class NameFieldTests
{
    private sealed class Known(Func<NameKind, Task<IReadOnlyList<NameChoice>?>> answer) : INameLists
    {
        public Known(params NameChoice[] names) : this(_ => Task.FromResult<IReadOnlyList<NameChoice>?>(names)) { }
        public Task<IReadOnlyList<NameChoice>?> ReadAsync(NameKind kind, CancellationToken ct = default) => answer(kind);
    }

    private static readonly NameChoice Desk = new("light.desk", "Desk", "light.desk"), Sofa = new("light.sofa", "Sofa", "light.sofa");

    private static (Window Window, List<NameFieldView> Fields) Show(Control view)
    {
        var window = new Window { Width = 360, Height = 700, Content = view };
        window.Show();
        DeckRig.Pump();
        return (window, view.GetVisualDescendants().OfType<NameFieldView>().Where(f => f.IsEffectivelyVisible).ToList());
    }

    private static Button ListButton(NameFieldView field) => field.FindControl<Button>("ListButton")!;

    [AvaloniaFact]
    public void AKnob_TakesTheDeviceFromTheList()
    {
        using var rig = new DeckRig();
        var knob = rig.Canvas.Knobs[0];
        knob.RotateAction = RollerActionType.HomeAssistantLightBrightness;
        var (window, fields) = Show(new KnobInspectorView { DataContext = knob });
        var field = Assert.Single(fields);
        Assert.True(ListButton(field).IsVisible);
        Assert.Equal(NameKind.HomeAssistantLevel, field.Kind);

        field.Lists = new Known(Desk, Sofa);
        ListButton(field).Flyout!.ShowAt(ListButton(field));
        Assert.True(DeckRig.PumpUntil(() => field.Picker.Results.Count == 2));
        field.Picker.Query = "sof";
        Assert.Equal(Sofa, Assert.Single(field.Picker.Results));
        field.Choose(Sofa);
        Assert.Equal("light.sofa", knob.RotateModes);
        Assert.False(ListButton(field).Flyout!.IsOpen);

        knob.RotateAction = RollerActionType.ObsSourceVolume;
        DeckRig.Pump();
        Assert.Equal((NameKind.ObsAudio, ""), (field.Kind, field.Text));
        window.Close();
    }

    [AvaloniaFact]
    public void TheField_FollowsTheKeyThatIsShown()
    {
        using var rig = new DeckRig();
        var (scene, other) = (rig.Key(0), rig.Key(1));
        scene.AssignedAction = DeckActionType.ObsSceneSwitch;
        scene.ActionParameter = "Game";
        other.AssignedAction = DeckActionType.TwitchSendMessage;
        other.ActionParameter = "Hello";
        var view = new KeyActionSettingsView { DataContext = scene };
        var (window, fields) = Show(view);
        var field = Assert.Single(fields);
        Assert.Equal(("Game", true), (field.Text, ListButton(field).IsVisible));

        view.DataContext = other;
        DeckRig.Pump();
        Assert.Equal(("Hello", false), (field.Text, ListButton(field).IsVisible));
        Assert.Equal(("Game", "Hello"), (scene.ActionParameter, other.ActionParameter));
        window.Close();
    }

    [AvaloniaFact]
    public void AnId_GivesTheKeyItsReadableName_ButNotOverATitleOfTheUser()
    {
        using var rig = new DeckRig();
        var key = rig.Key(0);
        key.AssignedAction = DeckActionType.DiscordJoinVoiceChannel;
        var (window, fields) = Show(new KeyActionSettingsView { DataContext = key });
        var field = Assert.Single(fields);

        field.Choose(new NameChoice("12", "General", "Friends"));
        Assert.Equal(("12", "General"), (key.ActionParameter, key.CustomTitle));
        field.Choose(new NameChoice("21", "Stage", "Work"));
        Assert.Equal(("21", "Stage"), (key.ActionParameter, key.CustomTitle));
        key.CustomTitle = "Talk";
        field.Choose(new NameChoice("12", "General", "Friends"));
        Assert.Equal(("12", "Talk"), (key.ActionParameter, key.CustomTitle));
        window.Close();
    }

    [AvaloniaFact]
    public void AnEmptyList_SaysWhy()
    {
        var picker = new MasterHub.Avalonia.ViewModels.Inspector.NamePickerViewModel();
        string Status(INameLists? lists) { var load = picker.LoadAsync(lists, NameKind.ObsScene); DeckRig.PumpUntil(() => load.IsCompleted); return picker.Status; }

        string away = Status(null), none = Status(new Known()), broken = Status(new Known(_ => throw new InvalidOperationException("test")));
        Assert.Contains("OBS Studio", away);
        Assert.Contains("OBS Studio", none);
        Assert.NotEqual(away, none);
        Assert.Equal(away, broken);
        Assert.Equal("", Status(new Known(Desk)));
        picker.Query = "nothing like it";
        Assert.NotEqual("", picker.Status);
        Assert.Empty(picker.Results);
    }

    [AvaloniaFact]
    public void AnAnswerAfterTheListWasClosed_IsDropped()
    {
        var late = new TaskCompletionSource<IReadOnlyList<NameChoice>?>();
        var picker = new MasterHub.Avalonia.ViewModels.Inspector.NamePickerViewModel();
        var load = picker.LoadAsync(new Known(_ => late.Task), NameKind.ObsScene);
        picker.Stop();
        late.SetResult([Desk]);
        Assert.True(DeckRig.PumpUntil(() => load.IsCompleted));
        Assert.Empty(picker.Results);
    }

    [AvaloniaFact]
    public void TheList_Picture()
    {
        var field = new NameFieldView { Kind = NameKind.HomeAssistantLevel, Text = "light.desk", Lists = new Known(Desk, Sofa, new NameChoice("cover.blind", "Blind in the living room", "cover.blind")), VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top, Margin = new(12) };
        Shot.Render(field, "name_field", 360, 330, _ =>
        {
            ListButton(field).Flyout!.ShowAt(ListButton(field));
            DeckRig.PumpUntil(() => field.Picker.Results.Count == 3);
        });
        Assert.Equal(3, field.Picker.Results.Count);
    }

    [AvaloniaFact]
    public void AHomeAssistantKey_ThatFails_IsMarked()
    {
        using var rig = new DeckRig();
        var key = rig.Key(0);
        key.AssignedAction = DeckActionType.HomeAssistantToggle;
        key.ActionParameter = "light.desk";
        rig.Home.Values["ToggleAsync"] = Task.FromResult(false);
        rig.Down(0); rig.Up(0);
        Assert.True(DeckRig.PumpUntil(() => rig.Canvas.Notices.Current.Count == 1));

        key = rig.Key(1);
        key.AssignedAction = DeckActionType.HomeAssistantCallService;
        key.ActionParameter = "light.turn_on light.desk";
        rig.Home.Values["CallServiceAsync"] = Task.FromResult(true);
        rig.Down(1); rig.Up(1);
        Assert.True(DeckRig.PumpUntil(() => rig.Home.Log("CallServiceAsync").Count == 1));
        Assert.StartsWith("CallServiceAsync(light, turn_on, ", rig.Home.Log("CallServiceAsync")[0]);

        key.ActionParameter = "turn on the light";
        rig.Down(1); rig.Up(1);
        Assert.True(DeckRig.PumpUntil(() => rig.Canvas.Notices.Current.Any(n => n.Text.Contains("light.turn_on"))));
        Assert.Single(rig.Home.Log("CallServiceAsync"));
    }

    [AvaloniaFact]
    public void AFader_AsksForTheNamesOfItsKind()
    {
        using var rig = new DeckRig();
        var slider = rig.Canvas.Sliders[0];
        slider.SetTarget(AudioTargetType.ObsSource, "", "OBS");
        var (window, fields) = Show(new SliderInspectorView { DataContext = slider });
        var field = Assert.Single(fields);
        Assert.Equal(NameKind.ObsAudio, field.Kind);
        field.Choose(new NameChoice("Mic/Aux", "Mic/Aux"));
        Assert.Equal("Mic/Aux", slider.TargetProcessName);
        slider.SetTarget(AudioTargetType.HomeAssistantLight, "", "HA");
        DeckRig.Pump();
        Assert.Equal(NameKind.HomeAssistantLevel, field.Kind);
        window.Close();
    }
}
