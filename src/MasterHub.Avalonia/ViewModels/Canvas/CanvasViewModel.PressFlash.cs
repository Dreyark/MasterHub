using System;
using MasterHub.Core.Actions;

namespace MasterHub.Avalonia.ViewModels.Canvas;

/// <summary>The short colour on a key that is pressed (T-34 #18, off by default).</summary>
public partial class CanvasViewModel
{
    /// <summary>How far the background of the key moves towards white.</summary>
    private const double FlashLight = 0.4;

    private void FlashPressedKey(KeyItemViewModel key)
    {
        if (!_profileService.GetAppSettings().FlashPressedKeys) return;
        if (IsSceneActive) return;       // the living deck answers with its ring
        if (IsBlankKey(key)) return;     // an empty key stays dark

        if (!global::Avalonia.Media.Color.TryParse(key.RenderBackgroundHex, out var colour)) colour = global::Avalonia.Media.Colors.Black;
        static byte Lighter(byte value) => (byte)Math.Round(value + (255 - value) * FlashLight);
        _deviceService.FlashKey(key.Index, Lighter(colour.R), Lighter(colour.G), Lighter(colour.B));
    }

    private static bool IsBlankKey(KeyItemViewModel key) =>
        key.AssignedAction == DeckActionType.None && !key.GestureBindings.Any && key.CurrentStateStep == null
        && string.IsNullOrEmpty(key.ImagePath) && string.IsNullOrWhiteSpace(key.CustomTitle);
}
