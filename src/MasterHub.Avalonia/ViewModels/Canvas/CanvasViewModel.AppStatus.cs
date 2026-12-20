using System;
using System.Linq;
using MasterHub.Core.Actions;
using MasterHub.Core.Localization;
using MasterHub.Core.Status;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Status keys (T-25): what the status board holds, put on the key as text and colour.</summary>
public partial class CanvasViewModel
{
    private bool HasAppStatusKeys => Keys.Any(k => k.IsAppStatusAction);

    /// <summary>Puts an "App status" key for <paramref name="source"/> on the first free key of the page; its number, or <c>null</c> when none is free.</summary>
    public int? PutAppStatusKey(string source)
    {
        var key = Keys.FirstOrDefault(k => k.AssignedAction == DeckActionType.None && string.IsNullOrEmpty(k.CustomTitle) && !k.HasCustomImage);
        if (key == null) return null;

        bool isNewKey = key.IsUntouched;
        key.AssignedAction = DeckActionType.AppStatus;
        if (isNewKey) key.ApplyNewKeyLook();
        key.ActionParameter = source;
        return key.Number;
    }

    /// <summary>Puts the current state on the key (or takes it off a key that no longer is one). <c>true</c> = redraw.</summary>
    private bool RefreshAppStatusKey(KeyItemViewModel key)
    {
        string? title = null, subtitle = null, background = null;
        bool waiting = false;

        if (key.IsAppStatusAction && _statusBoard != null)
        {
            var status = AppStatusSummary.For(_statusBoard.Items, key.ActionParameter);
            string state = status.Found ? StateText(status.State) : LocalizationService.Instance.GetString("AppStatus_None", "No data");
            string headline = status.Found ? StateSymbol(status.State) + " " + state : state;
            string name = !status.Found ? key.ActionParameter
                : status.Count > 1 ? $"{status.Label} +{status.Count - 1}"
                : status.Detail.Length > 0 ? $"{status.Label} {status.Detail}" : status.Label;

            // a title the user typed stays; the state then takes the line under it
            bool own = !string.IsNullOrWhiteSpace(key.CustomTitle) && key.CustomTitle != key.GetOriginalActionTitle();
            title = own ? null : headline;
            subtitle = own ? headline : name;
            background = status.Found ? StateColor(status.State) : null;
            waiting = status.Found && status.State == AppState.Waiting;
        }

        bool changed = key.AppStatusTitle != title || key.AppStatusSubtitle != subtitle ||
                       key.AppStatusBackground != background || key.AppStatusWaiting != waiting;
        (key.AppStatusTitle, key.AppStatusSubtitle, key.AppStatusBackground, key.AppStatusWaiting) = (title, subtitle, background, waiting);
        return changed;
    }

    internal static string StateText(AppState state)
    {
        var loc = LocalizationService.Instance;
        return state switch
        {
            AppState.Waiting => loc.GetString("AppStatus_Waiting", "Waiting"),
            AppState.Working => loc.GetString("AppStatus_Working", "Working"),
            AppState.Done => loc.GetString("AppStatus_Done", "Done"),
            AppState.Error => loc.GetString("AppStatus_Error", "Error"),
            AppState.Offline => loc.GetString("AppStatus_Offline", "Offline"),
            _ => loc.GetString("AppStatus_Idle", "Idle")
        };
    }

    internal static string StateSymbol(AppState state) => state switch
    {
        AppState.Waiting => "✋",
        AppState.Working => "⟳",
        AppState.Done => "✓",
        AppState.Error => "✕",
        AppState.Idle => "●",
        _ => "–"
    };

    // idle keeps the key's own colour: nothing is going on
    private static string? StateColor(AppState state) => state switch
    {
        AppState.Waiting => "#B45309",
        AppState.Working => "#1D4ED8",
        AppState.Done => "#15803D",
        AppState.Error => "#B91C1C",
        AppState.Offline => "#18181B",
        _ => null
    };
}
