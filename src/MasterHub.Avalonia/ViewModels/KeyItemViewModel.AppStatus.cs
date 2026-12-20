using MasterHub.Core.Actions;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>What a status key shows right now (T-25). Nothing of it is saved.</summary>
public partial class KeyItemViewModel
{
    public bool IsAppStatusAction => AssignedAction == DeckActionType.AppStatus;

    public string? AppStatusTitle { get; set; }
    public string? AppStatusSubtitle { get; set; }
    public string? AppStatusBackground { get; set; }

    /// <summary>Something waits for the user: the key pulses until it no longer does.</summary>
    public bool AppStatusWaiting { get; set; }
}
