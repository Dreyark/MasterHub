using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Packages;

namespace MasterHub.Tests;

/// <summary>The multi-state key: how its states are kept, and that nothing hides inside them from the checks.</summary>
public sealed class MultiStateTests
{
    private const string TwoStates = "{\"states\":[{\"title\":\"On\",\"action\":\"MicMute\"},{\"title\":\"Off\",\"action\":\"MicMute\"}]}";

    private static ValidationResult Validate(string control, string action, string parameter, bool assistant = false) =>
        ProfileValidator.Validate(new List<ControlChange> { new() { Control = control, Action = action, Parameter = parameter } },
            limits: assistant ? new AssistantLimits() : null);

    [Fact]
    public void TheStates_SurviveWritingAndReading()
    {
        var model = new MultiStateModel
        {
            States = { new KeyStateStep { Title = "A", Action = DeckActionType.MediaNext }, new KeyStateStep { BackgroundColorHex = "#112233" } }
        };

        var read = MultiStateModel.Parse(model.ToParameterString());

        Assert.Equal(2, read.States.Count);
        Assert.Equal(("A", DeckActionType.MediaNext), (read.States[0].Title, read.States[0].Action));
        Assert.Equal("#112233", read.States[1].BackgroundColorHex);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"states\":7}")]
    [InlineData("{\"states\":[null]}")]
    public void GarbageHasNoStates(string parameter) => Assert.Empty(MultiStateModel.Parse(parameter).States);

    [Theory]
    [InlineData(DeckActionType.MultiState)]
    [InlineData(DeckActionType.ConditionalAction)]
    [InlineData(DeckActionType.SystemShutdown)]
    [InlineData(DeckActionType.TimerCountdown)]
    public void SomeActions_CannotBeInAState(DeckActionType action) => Assert.False(MultiStateModel.CanBeStateAction(action));

    [Fact]
    public void TheApi_TakesAGoodKey() => Assert.Empty(Validate("keys.0", "MultiState", TwoStates).Errors);

    [Theory]
    [InlineData("keys.0", "{\"states\":[{\"action\":\"MicMute\"}]}")]
    [InlineData("keys.0", "{\"states\":[{\"action\":\"SystemShutdown\"},{}]}")]
    [InlineData("keys.0", "{\"states\":[{\"action\":\"OpenWebsite\",\"parameter\":\"file:///c\"},{}]}")]
    [InlineData("keys.0:hold", TwoStates)]
    [InlineData("knobs.0:press", TwoStates)]
    public void TheApi_RefusesABadOne(string control, string parameter) => Assert.NotEmpty(Validate(control, "MultiState", parameter).Errors);

    [Fact]
    public void AnAssistant_CannotHideAnythingInAState()
    {
        const string url = "{\"states\":[{\"action\":\"HttpRequest\",\"parameter\":\"http://example.com\"},{}]}";
        const string close = "{\"states\":[{\"action\":\"CloseApplication\",\"parameter\":\"notepad\"},{}]}";

        Assert.NotEmpty(Validate("keys.0", "MultiState", url, assistant: true).Errors);
        Assert.NotEmpty(Validate("keys.0", "MultiState", close, assistant: true).Errors);   // only ever on a hold
        Assert.Empty(Validate("keys.0", "MultiState", TwoStates, assistant: true).Errors);
    }

    [Fact]
    public void AnAssistant_CannotHideAnythingInAConditionEither()
    {
        string shutdown = new ConditionalActionModel { Target = "x", IfTrueAction = DeckActionType.SystemShutdown }.ToParameterString();

        Assert.NotEmpty(Validate("keys.0", "ConditionalAction", shutdown, assistant: true).Errors);
        Assert.Empty(Validate("keys.0:hold", "ConditionalAction", shutdown, assistant: true).Errors);
    }

    [Fact]
    public void AnImport_IsToldAboutTheProgramsInTheStates()
    {
        var profile = new ProfileModel
        {
            Keys =
            {
                new KeyAssignmentModel { Index = 0, Action = DeckActionType.MultiState,
                    ActionParameter = "{\"states\":[{\"action\":\"OpenApplication\",\"parameter\":\"calc.exe\"},{}]}" },
                new KeyAssignmentModel { Index = 1, Action = DeckActionType.MultiState, ActionParameter = TwoStates }
            }
        };

        var risk = Assert.Single(ProgramScanner.Scan(profile));
        Assert.Equal(1, risk.Key);
        Assert.Contains("calc.exe", risk.Detail);
    }
}
