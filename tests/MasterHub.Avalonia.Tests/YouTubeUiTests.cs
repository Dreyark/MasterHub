using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels.Pages;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations;
using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Profiles;

namespace MasterHub.UiTests;

/// <summary>The YouTube card in the settings, and the viewers key that keeps itself up to date.</summary>
public sealed class YouTubeUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_yt_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private sealed class Page(string html) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(html) });
        }
    }

    [AvaloniaFact]
    public async Task TheCard_StoresTheChannel_AndSaysWhatYouTubeAnswered()
    {
        var profiles = new ProfileService(_dir);
        var page = new Page("\"isLive\":true,\"originalViewCount\":\"7691\"");
        using var youTube = new YouTubeService(page);
        var card = new YouTubeCardViewModel(youTube, profiles) { Channel = " @ann " };

        await card.CheckCommand.ExecuteAsync(null);

        Assert.Equal("@ann", profiles.GetYouTubeSettings().Channel);
        Assert.Equal(["https://www.youtube.com/@ann/live"], page.Asked);
        Assert.Contains("@ann", card.Status);
        Assert.Contains("7691", card.Status);
        Shot.Render(new MasterHub.Avalonia.Views.Pages.YouTubeSettingsCardView { DataContext = card }, "settings_youtube", 620, 300);

        card.ApiKey = " key-1 ";
        card.SaveCommand.Execute(null);
        Assert.Equal("key-1", profiles.GetYouTubeSettings().ApiKey);
        Assert.Equal("key-1", youTube.ApiKey);   // used at once, not after a restart
    }

    [AvaloniaFact]
    public async Task ViewersKeys_FollowTheirOwnChannel_WithoutAPress()
    {
        var viewers = new Dictionary<string, StreamAudience?> { ["@ann"] = new(true, 1500), ["@bob"] = new(false, 0), [""] = null };
        using var live = new LiveValueService(audience: (_, channel, _) => Task.FromResult(viewers[channel]));
        using var rig = new DeckRig(liveValues: live);
        rig.Pick(rig.Save("Tube", new[] { K("@ann"), K("@bob"), K("") }));

        await live.TickAsync();

        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LiveValueText != null && rig.Key(1).LiveValueText != null && rig.Key(2).LiveValueText != null));
        Assert.Equal([$"{1.5:0.#}K", "OFFLINE", "–"], new[] { 0, 1, 2 }.Select(i => rig.Key(i).LiveValueText));

        viewers["@ann"] = new(true, 12);
        rig.Canvas.ExecuteKeyAction(rig.Key(0));   // a press does not wait for the next minute
        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LiveValueText == "12"));
        Assert.Equal("OFFLINE", rig.Key(1).LiveValueText);

        rig.Canvas.ExecuteKeyAction(rig.Key(2));
        Assert.True(DeckRig.PumpUntil(() => rig.Key(2).LastActionFailed));
        Assert.False(rig.Key(0).LastActionFailed);
    }

    [AvaloniaFact]
    public async Task AnotherChannelTypedInTheInspector_IsAskedFor()
    {
        var asked = new List<string>();
        using var live = new LiveValueService(audience: (_, channel, _) => { asked.Add(channel); return Task.FromResult<StreamAudience?>(new(true, 3)); });
        using var rig = new DeckRig(liveValues: live);
        rig.Pick(rig.Save("Tube", new[] { K("@ann") }));
        await live.TickAsync();

        rig.Key(0).ActionParameter = "@bob";
        DeckRig.Pump();
        await live.TickAsync();

        Assert.Equal(["@ann", "@bob"], asked);
    }

    private static KeyAssignmentModel K(string channel) => new() { Action = DeckActionType.YouTubeLiveViewers, ActionParameter = channel };
}
