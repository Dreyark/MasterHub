using MasterHub.Core.Actions;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Keys, rollers and knobs for a Razer mouse and a Wooting keyboard.</summary>
public partial class CanvasViewModel
{
    private readonly Lock _peripheralLock = new();
    private Task _peripheralWork = Task.CompletedTask;

    /// <summary>
    /// Runs a command for the mouse or the keyboard after the ones before it and away from the window: a device may take a second to answer.
    /// </summary>
    private Task<bool> OnPeripheral(Func<bool> command)
    {
        lock (_peripheralLock)
        {
            var next = _peripheralWork.ContinueWith(_ => command(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            _peripheralWork = next;
            return next;
        }
    }

    private bool TryExecuteRazerAction(KeyItemViewModel key)
    {
        string parameter = key.ActionParameter;
        Func<bool>? command = key.AssignedAction switch
        {
            DeckActionType.RazerDpiCycle when int.TryParse(parameter, out int dpi) && dpi > 0 => () => _razerService.SetDpi(dpi),
            DeckActionType.RazerDpiCycle => _razerService.CycleDpiNext,
            DeckActionType.RazerDpiUp => () => _razerService.CycleDpi(1),
            DeckActionType.RazerDpiDown => () => _razerService.CycleDpi(-1),
            DeckActionType.RazerDpi400 => () => _razerService.SetDpi(400),
            DeckActionType.RazerDpi800 => () => _razerService.SetDpi(800),
            DeckActionType.RazerDpi1600 => () => _razerService.SetDpi(1600),
            DeckActionType.RazerDpi3200 => () => _razerService.SetDpi(3200),
            DeckActionType.RazerDpi6400 => () => _razerService.SetDpi(6400),
            DeckActionType.RazerPollingRateCycle when int.TryParse(parameter.Replace("Hz", "").Trim(), out int hz) && hz > 0 => () => _razerService.SetPollingRate(hz),
            DeckActionType.RazerPollingRateCycle => _razerService.CyclePollingRateNext,
            DeckActionType.RazerPollingRateUp => () => _razerService.CyclePollingRate(1),
            DeckActionType.RazerPollingRateDown => () => _razerService.CyclePollingRate(-1),
            DeckActionType.RazerPollingRate125 => () => _razerService.SetPollingRate(125),
            DeckActionType.RazerPollingRate500 => () => _razerService.SetPollingRate(500),
            DeckActionType.RazerPollingRate1000 => () => _razerService.SetPollingRate(1000),
            DeckActionType.RazerPollingRate2000 => () => _razerService.SetPollingRate(2000),
            DeckActionType.RazerPollingRate4000 => () => _razerService.SetPollingRate(4000),
            DeckActionType.RazerPollingRate8000 => () => _razerService.SetPollingRate(8000),
            _ => null
        };
        if (command != null) Track(key, OnPeripheral(command), ServiceText.Of("RazerRefused"));
        // Only old profiles still have these keys: the command for the profiles in the memory of the mouse is not known.
        else if (key.IsRazerProfileAction) ReportActionResult(key, ActionResult.Failed(ServiceText.Of("RazerNoProfiles")));
        else return false;
        return true;
    }

    private bool TryExecuteWootingAction(KeyItemViewModel key)
    {
        Func<bool>? command = key.AssignedAction switch
        {
            DeckActionType.WootingProfileCycle or DeckActionType.WootingProfileNext => () => _wootingService.CycleProfile(1),
            DeckActionType.WootingProfilePrev => () => _wootingService.CycleProfile(-1),
            DeckActionType.WootingProfileDigital => () => _wootingService.SwitchProfile(0),
            DeckActionType.WootingProfile1 => () => _wootingService.SwitchProfile(1),
            DeckActionType.WootingProfile2 => () => _wootingService.SwitchProfile(2),
            DeckActionType.WootingProfile3 => () => _wootingService.SwitchProfile(3),
            _ => null
        };
        if (command == null) return false;
        Track(key, OnPeripheral(command), ServiceText.Of("WootingRefused"));
        return true;
    }
}
