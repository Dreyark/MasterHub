using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;

namespace MasterHub.UiTests;

/// <summary>The keys that put the song that plays on a Spotify playlist, or take it off.</summary>
public sealed class SpotifyPlaylistKeyTests
{
    [AvaloniaFact]
    public async Task TheKey_PassesItsPlaylist_AndShowsTheReasonWhenItFails()
    {
        using var rig = new DeckRig();
        rig.Pick(rig.Save("Music", new[]
        {
            new KeyAssignmentModel { Index = 0, Action = DeckActionType.SpotifyPlaylistAdd, ActionParameter = "Evening" },
            new KeyAssignmentModel { Index = 1, Action = DeckActionType.SpotifyPlaylistRemove, ActionParameter = "Evening" }
        }));
        rig.Spotify.Values["ChangePlaylistAsync"] = Task.FromResult(ActionResult.Failed("sign in once more"));

        rig.Canvas.ExecuteKeyAction(rig.Canvas.Keys[0]);
        rig.Canvas.ExecuteKeyAction(rig.Canvas.Keys[1]);

        Assert.Equal(new object?[] { true, false }, rig.Spotify.Calls.Where(c => c.Name == "ChangePlaylistAsync").Select(c => c.Args[1]));
        for (int i = 0; i < 100 && rig.Canvas.Notices.Current.Count < 2; i++)
        {
            await Task.Delay(10);
            DeckRig.Pump();
        }
        Assert.True(rig.Canvas.Keys[0].LastActionFailed);
        Assert.All(rig.Canvas.Notices.Current, n => Assert.Contains("sign in once more", n.Text));
        Assert.Equal(2, rig.Canvas.Notices.Current.Count);
        Assert.True(rig.Canvas.Keys[0].RequiresActionParameter);
    }
}
