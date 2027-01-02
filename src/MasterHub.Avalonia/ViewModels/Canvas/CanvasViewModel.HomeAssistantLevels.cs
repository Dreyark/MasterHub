using System;
using System.Globalization;
using System.Threading.Tasks;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Localization;
using MasterHub.Core.Notices;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>Faders, knobs, rollers and the dial on a device of Home Assistant that has a level. They are sent like the sources of a mixer.</summary>
public partial class CanvasViewModel
{
    private HomeAssistantLevels? _homeLevels;

    private HomeAssistantLevels? HomeLevels => _homeAssistantService == null ? null : _homeLevels ??= new HomeAssistantLevels(_homeAssistantService);

    private async Task<bool> SetHomeLevelAsync(string entity, int percent) =>
        await ToldAsync(entity, HomeLevels is { } levels ? await levels.SetAsync(entity, percent) : null);

    /// <param name="entity">Empty = the first light.</param>
    private async Task<bool> TurnHomeLevelAsync(string entity, int detents)
    {
        if (HomeLevels is not { } levels) return false;
        if (entity.Length == 0) entity = levels.FirstLight();

        var level = await levels.StepAsync(entity, detents);
        if (level is { } now && ShowsValuesOnDial)
        {
            string name = _homeAssistantService!.GetEntity(entity)?.FriendlyName ?? entity;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_disposed) return;
                if (now.HasOwnUnit) _overlay!.ShowCaption(name, now.Value.ToString("0.##", CultureInfo.CurrentCulture));
                else _overlay!.ShowValue(name, now.Percent);
            });
        }
        return await ToldAsync(entity, level);
    }

    private async Task<bool> ToldAsync(string entity, HomeAssistantLevel? level)
    {
        if (level != null) await Task.Delay(HomeAssistantLevels.RestOf(entity));
        else if (!_disposed)
        {
            Notices.Post(NoticeLevel.Warning, string.Format(LocalizationService.Instance.GetString("Notice_HomeLevel",
                "Home Assistant did not set \"{0}\". It is not connected, or this device has nothing to set in steps."), entity), "homelevel:" + entity);
        }
        return level != null;
    }
}
