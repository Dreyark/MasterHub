using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Devices;
using MasterHub.Core.Profiles;
using MasterHub.Core.Profiles.Packages;

namespace MasterHub.Tests;

/// <summary>A state of a multi-state key may have its own picture: packages carry it, the API never takes a path.</summary>
public sealed class StatePictureTests
{
    private static string Parameter(string? picture) => new MultiStateModel
    {
        States = { new KeyStateStep { ImagePath = picture }, new KeyStateStep { Title = "off" } }
    }.ToParameterString();

    [Fact]
    public void WithoutAPicture_TheParameterReadsAsBefore()
    {
        Assert.DoesNotContain("imagePath", Parameter(null));
        Assert.DoesNotContain("imagePath", Parameter(""));
    }

    [Fact]
    public void TheStatePictures_AreAmongThePathsOfAProfile_AndCanBeRewritten()
    {
        var key = new KeyAssignmentModel { Action = DeckActionType.MultiState, ActionParameter = Parameter(@"C:\pictures\on.png") };
        var profile = new ProfileModel { Keys = new() { key } };

        Assert.Contains(@"C:\pictures\on.png", ProfilePaths.Collect(profile));

        ProfilePaths.Rewrite(profile, _ => "images/abc.png");
        Assert.Equal("images/abc.png", MultiStateModel.Parse(key.ActionParameter).States[0].ImagePath);

        ProfilePaths.Rewrite(profile, _ => null);
        Assert.DoesNotContain("imagePath", key.ActionParameter);
        Assert.Equal("off", MultiStateModel.Parse(key.ActionParameter).States[1].Title);
    }

    [Fact]
    public void TheApi_RefusesAStatePicture()
    {
        var change = new ControlChange { Control = "keys.0", Action = "MultiState", Parameter = Parameter(@"C:\pictures\on.png") };

        var refused = ProfileValidator.Validate(new ControlChange[] { change }, 1, null);
        change.Parameter = Parameter(null);
        var accepted = ProfileValidator.Validate(new ControlChange[] { change }, 1, null);

        Assert.Contains(refused.Errors, e => e.Contains("imagePath"));
        Assert.Empty(accepted.Errors);
    }
}
