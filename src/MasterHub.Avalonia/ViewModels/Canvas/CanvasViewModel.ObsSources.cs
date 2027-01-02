using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Threading;
using MasterHub.Core.Actions;
using MasterHub.Core.Integrations.Obs;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Keys for one source or filter of OBS: whether it is muted, shown or on. OBS is asked only for the keys on the deck.</summary>
public partial class CanvasViewModel
{
    private readonly Dictionary<(DeckActionType Action, string Name), bool> _obsSourceStates = new();
    private bool _obsSourcesReading;
    private bool _obsSourcesAgain;

    private static (DeckActionType Action, string Name) ObsSourceOf(KeyItemViewModel key) => (key.AssignedAction, (key.ActionParameter ?? "").Trim());

    /// <summary>These events can change what such a key shows; the answer is read again instead of being worked out from each of them.</summary>
    private void OnObsEvent(string type, JsonElement data)
    {
        if (type is "InputMuteStateChanged" or "SceneItemEnableStateChanged" or "SourceFilterEnableStateChanged" or "CurrentProgramSceneChanged" or "CurrentSceneCollectionChanged")
            Dispatcher.UIThread.Post(() => _ = RefreshObsSourceKeysAsync());
    }

    /// <summary>Asks OBS for the sources on the deck. A call while one is running makes that one go round once more.</summary>
    private async Task RefreshObsSourceKeysAsync()
    {
        if (_obsSourcesReading)
        {
            _obsSourcesAgain = true;
            return;
        }

        _obsSourcesReading = true;
        try
        {
            do
            {
                _obsSourcesAgain = false;
                var shown = Keys.Where(k => k.AssignedAction is DeckActionType.ObsSourceMute or DeckActionType.ObsSourceVisibility or DeckActionType.ObsFilterToggle)
                    .Select(ObsSourceOf).Where(s => s.Name.Length > 0).Distinct().ToList();
                foreach (var source in shown)
                {
                    bool? on = !_obsService.IsConnected ? null : source.Action switch
                    {
                        DeckActionType.ObsSourceMute => await _obsService.GetSourceMutedAsync(source.Name),
                        DeckActionType.ObsSourceVisibility => await _obsService.GetSourceVisibleAsync(source.Name),
                        _ => await _obsService.GetFilterEnabledAsync(source.Name)
                    };
                    if (_disposed) return;
                    if (on is { } known) _obsSourceStates[source] = known;
                    else _obsSourceStates.Remove(source);
                }
                foreach (var action in shown.Select(s => s.Action).Distinct()) ShowReportedState(action);
            }
            while (_obsSourcesAgain);
        }
        catch (Exception ex) { MasterHub.Core.Diagnostics.AppLog.Ignored(ex); }   // the connection closed meanwhile
        finally { _obsSourcesReading = false; }
    }
}
