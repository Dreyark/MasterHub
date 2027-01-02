using MasterHub.Core.Actions;
using MasterHub.Core.Profiles;
using MasterHub.Core.Rendering;

namespace MasterHub.Core.Api;

/// <summary>
/// What a key says when only its action was given (W-16): the sign and the short name the renderer knows for that action. An empty
/// title means "draw nothing", so without this a key set through the API would work but be blank on the deck.
/// </summary>
public static class ActionSign
{
    /// <summary>The title and subtitle for <paramref name="action"/>; both empty when the key labels itself.</summary>
    public static (string Title, string Subtitle) For(DeckActionType action, int buttonNumber = 1)
    {
        if (LabelsItself(action)) return ("", "");
        var (icon, name) = ButtonImageRenderer.GetActionDetails(action, buttonNumber);
        if (icon.Length == 0 && name.Length == 0) return (action.ToString(), "");
        return ShowsLiveValue(action) ? (name, "") : (icon, name);   // the value takes the line under the name
    }

    /// <summary>The label comes from the states of the key or from the watched program, not from the key.</summary>
    internal static bool LabelsItself(DeckActionType action) =>
        action is DeckActionType.None or DeckActionType.MultiState or DeckActionType.AppStatus or DeckActionType.StreamDeckPluginAction;

    /// <summary>Actions that write a value (or the time left) into the subtitle of their key.</summary>
    public static bool ShowsLiveValue(DeckActionType action) => action is
        DeckActionType.DisplayCpuUsage or DeckActionType.DisplayRamUsage or DeckActionType.DisplayGpuUsage or
        DeckActionType.DisplayCpuTemp or DeckActionType.DisplayGpuTemp or DeckActionType.DisplayNetworkSpeed or
        DeckActionType.DisplayDiskUsage or DeckActionType.DisplayClock or DeckActionType.DisplayDate or DeckActionType.DisplayFps or
        DeckActionType.NowPlaying or DeckActionType.YouTubeLiveViewers or DeckActionType.LiveValue or
        DeckActionType.TimerCountdown or DeckActionType.TimerPomodoro or DeckActionType.TimerStopwatch;

    /// <summary>Gives <paramref name="key"/> the sign of its new action when it would show nothing, or still shows that of the action before.</summary>
    internal static void Put(KeyAssignmentModel key, DeckActionType before, ControlChange change)
    {
        if (change.Title != null || change.Subtitle != null) return;   // also an empty text: blank on purpose

        string title = key.CustomTitle ?? "", subtitle = key.CustomSubtitle ?? "";
        bool isBlank = title.Length == 0 && subtitle.Length == 0;
        bool isOldSign = !isBlank && (title, subtitle) == For(before, key.Index + 1);
        bool hasPicture = !string.IsNullOrEmpty(change.ImagePath ?? key.ImagePath);
        if (!isOldSign && (!isBlank || hasPicture)) return;

        (key.CustomTitle, key.CustomSubtitle) = hasPicture ? ("", "") : For(key.Action, key.Index + 1);
    }
}
