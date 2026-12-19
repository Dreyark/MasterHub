using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Devices;

namespace MasterHub.Core.Tests;

/// <summary>T-18: the parameter of the "Lighting effect" action, and its checks for the API.</summary>
public class LightingActionTests
{
    [Theory]
    [InlineData("base:breathing:#ff0000:60", LightingTarget.Base, LedEffect.Breathing, "#FF0000", 60)]
    [InlineData("knobs:rainbow", LightingTarget.Knobs, LedEffect.Rainbow, null, null)]
    [InlineData("FADERS:Static:#00ff80", LightingTarget.Faders, LedEffect.Static, "#00FF80", null)]
    [InlineData("all:wave:30:#112233", LightingTarget.All, LedEffect.Wave, "#112233", 30)]       // colour and speed in any order
    [InlineData(" base : strobe ", LightingTarget.Base, LedEffect.Strobe, null, null)]
    [InlineData("all:off", LightingTarget.All, LedEffect.Disable, null, null)]
    public void AGoodParameter_IsUnderstood(string text, LightingTarget target, LedEffect effect, string? colour, int? speed)
    {
        var c = LightingAction.Parse(text)!;

        Assert.Equal(target, c.Target);
        Assert.Equal(effect, c.Effect);
        Assert.Equal(colour, c.ColorHex);
        Assert.Equal(speed, c.Speed);
        Assert.False(c.IsRevert);
    }

    [Fact]
    public void Profile_GivesTheLightsBack_AndTakesNothingElse()
    {
        var back = LightingAction.Parse("all:profile")!;
        Assert.True(back.IsRevert);
        Assert.Equal(LightingTarget.All, back.Target);

        Assert.Null(LightingAction.Parse("base:profile:#ff0000"));
        Assert.Contains("takes no colour", LightingAction.Problem("base:profile:50")!);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("base")]                         // no effect
    [InlineData("rollers:rainbow")]              // the roller has no LEDs: there is no such target
    [InlineData("2:rainbow")]                    // a number is not a target
    [InlineData("base:disco")]
    [InlineData("base:3")]                       // nor is a number an effect
    [InlineData("base:static:red")]
    [InlineData("base:static:#ff0000:#00ff00")]  // two colours
    [InlineData("base:breathing:101")]           // speed 0-100
    [InlineData("base:breathing:50:60")]         // two speeds
    public void ABadParameter_IsRefused_WithAReason(string? text)
    {
        Assert.Null(LightingAction.Parse(text));
        Assert.False(string.IsNullOrWhiteSpace(LightingAction.Problem(text)));
    }

    [Fact]
    public void TheReasonNamesWhatWouldBeAccepted()
    {
        Assert.Contains("base", LightingAction.Problem("rollers:rainbow")!);
        Assert.Contains("rainbow", LightingAction.Problem("base:disco")!);
        Assert.Null(LightingAction.Problem("base:rainbow"));
    }

    [Fact]
    public void FormatAndParse_AreEachOthersInverse()
    {
        foreach (string text in new[] { "base:breathing:#ff0000:60", "knobs:rainbow", "all:profile", "faders:static:#00ff80", "all:off" })
            Assert.Equal(text, LightingAction.Format(LightingAction.Parse(text)!));
    }

    [Fact]
    public void OnlyTheEffectsThatLookLikeOneColour_NeedOne()
    {
        Assert.True(LightingAction.NeedsColor(LedEffect.Static));
        Assert.True(LightingAction.NeedsColor(LedEffect.Breathing));
        Assert.True(LightingAction.NeedsColor(LedEffect.Strobe));
        Assert.False(LightingAction.NeedsColor(LedEffect.Rainbow));
        Assert.False(LightingAction.NeedsColor(LedEffect.Disable));
    }

    [Fact]
    public void TheApiChecksTheParameterLikeAnyOther()
    {
        ValidationResult Check(string? parameter) => ProfileValidator.Validate(
            new[] { new ControlChange { Control = "keys.3", Action = "LightingEffect", Parameter = parameter } }, 1);

        Assert.True(Check("base:breathing:#ff0000").IsValid);
        Assert.True(Check("all:profile").IsValid);

        var bad = Check("base:disco");
        Assert.False(bad.IsValid);
        Assert.Contains("LightingEffect", bad.Errors.Single());
        Assert.False(Check(null).IsValid);
    }

    [Fact]
    public void AnAssistantMayUseIt_ItOnlyChangesLights()
    {
        var result = ProfileValidator.Validate(
            new[] { new ControlChange { Control = "keys.0", Action = "LightingEffect", Parameter = "base:breathing:#ff9800" } }, 1, new AssistantLimits(false));

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }
}
