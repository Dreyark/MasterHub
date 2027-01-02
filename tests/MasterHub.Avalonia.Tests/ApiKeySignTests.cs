using Avalonia.Headless.XUnit;
using MasterHub.Core.Actions;
using MasterHub.Core.Api;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.UiTests;

/// <summary>What the deck gets for a key that was set through the API with an action and nothing else (W-16).</summary>
public class ApiKeySignTests
{
    private static byte[] OnDeck(DeckRig rig, params ControlChange[] changes)
    {
        var profile = rig.Save("Api", Array.Empty<KeyAssignmentModel>());
        foreach (var change in changes) ProfileValidator.Apply(profile, new List<ControlChange> { change });
        rig.Profiles.SaveProfile(profile);
        rig.Pick(profile);
        rig.Canvas.RenderKeyVisual(rig.Key(0), sendToHardware: true);
        return rig.Key(0).RenderedJpegBytes!;
    }

    private static byte[] Png(byte[] jpeg)
    {
        using var bitmap = SkiaSharp.SKBitmap.Decode(jpeg);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [AvaloniaTheory]
    [InlineData(null, null)]
    [InlineData("Next song", null)]
    [InlineData(null, "song")]
    [InlineData("", "")]
    public void TheDeck_ShowsWhatThePreviewShowed(string? title, string? subtitle)
    {
        using var rig = new DeckRig();
        var change = new ControlChange { Control = "keys.0", Action = "MediaNext", Title = title, Subtitle = subtitle };

        Assert.Equal(KeyPreview.Render(change).Png, Png(OnDeck(rig, change)));
    }

    [AvaloniaFact]
    public void ASwitchedOnKey_KeepsItsLabel()
    {
        using var rig = new DeckRig();
        OnDeck(rig, new ControlChange { Control = "keys.0", Action = "MicMute" });
        var key = rig.Key(0);
        key.IsActiveToggleState = true;
        rig.Canvas.RenderKeyVisual(key, sendToHardware: true);

        byte[] blank = ButtonImageRenderer.RenderCustomKeyJpeg(DeckActionType.MicMute, 1, "", "", key.RenderBackgroundHex, key.RenderTextColorHex, null, isActiveState: true);
        Assert.NotEqual(blank, key.RenderedJpegBytes);
    }

    [AvaloniaFact]
    public void ATimerKey_StillShowsItsPhase()
    {
        using var rig = new DeckRig();
        OnDeck(rig, new ControlChange { Control = "keys.0", Action = "TimerPomodoro" });
        rig.Key(0).TimerTitle = "BREAK";

        Assert.NotEqual("", rig.Key(0).CustomTitle);
        Assert.Equal("BREAK", rig.Key(0).TimerTitleOverride);   // the sign is no title the user typed

        rig.Key(0).CustomTitle = "Tea";
        Assert.Null(rig.Key(0).TimerTitleOverride);
    }
}
