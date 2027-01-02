using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Avalonia.Services;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.HomeAssistant;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Integrations.StreamDeck;
using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Vlc;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Media;
using MasterHub.Core.Models;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Canvas;

public partial class CanvasViewModel
{

    private void OnKeyRenderedByService(int keyIndex, byte[] jpeg)
    {
        if (_animatedKeyRenderer.IsAnimating(keyIndex)) return;

        int version = _pageRenderVersion;
        Dispatcher.UIThread.Post(() =>
        {
            if (version != _pageRenderVersion) return;
            if (keyIndex >= 0 && keyIndex < Keys.Count)
            {
                Keys[keyIndex].SetRenderedJpeg(jpeg);
            }
        });
    }

    private void OnAnimatedFrameRendered(int keyIndex, int frameIndex, byte[] jpeg)
    {
        if (_isUiSuspended) return;

        int version = _pageRenderVersion;
        Dispatcher.UIThread.Post(() =>
        {
            if (_isUiSuspended) return;
            if (version != _pageRenderVersion) return;
            if (!_animatedKeyRenderer.IsAnimating(keyIndex)) return;
            if (keyIndex < 0 || keyIndex >= Keys.Count) return;

            var key = Keys[keyIndex];
            bool isStateActive = (key.IsActiveToggleState || key.IsPressed);
            string effectiveMedia = (isStateActive && key.HasActiveImage)
                ? key.ActiveImagePath
                : key.CurrentStateStep?.ImagePath ?? key.ImagePath;

            if (!MediaValidationService.IsAnimatedOrVideo(effectiveMedia) && WantedMotion(key) == MasterHub.Core.Profiles.KeyMotionKind.None) return;

            key.SetRenderedJpeg(jpeg);
        });
    }

    private void OnKeyChanged(KeyItemViewModel key)
    {
        RefreshTimerKey(key);                 // T-13: an edited timer key follows its timer at once
        RefreshLook(key, LookSignalSource);   // T-12: an edited rule/label takes effect at once (before the demand pass)
        UpdateMonitoringDemand();
        UpdateKeyMonitoringValue(key);
        RenderKeyVisual(key, sendToHardware: true);
        RefreshOtherMovingKeys(key);
        ScheduleAutoSave();
    }

    public void RenderKeyVisual(KeyItemViewModel key, bool sendToHardware)
    {
        if (key == null || key.Index < 0 || key.Index >= Keys.Count) return;

        // A Hold / Double / conditional action runs on a throw-away key that carries the real key's index. If such a key were
        // drawn, its bare default look (no label, no picture) would land on the LCD of the real key. The picture of a key
        // belongs to the key, not to the gesture that ran: always draw the real key.
        key = Keys[key.Index];

        try
        {
            SyncStateIndex(key);
            RefreshAppStatusKey(key);
            var state = key.CurrentStateStep;
            // a state has its own look; the on/off memory of an action it ran earlier must not change it
            bool isToggled = state == null && key.IsActiveToggleState;
            bool isStateActive = (isToggled || key.IsPressed);
            // a state may have a picture of its own; it fills the key, whatever the fit of the key's picture is
            string? statePicture = state?.ImagePath;
            string picture = statePicture ?? key.ImagePath;
            string fit = statePicture != null ? "Cover" : key.ImageFitMode;
            int zoom = statePicture != null ? 100 : key.ImageScale;
            int panX = statePicture != null ? 0 : key.ImageOffsetX;
            int panY = statePicture != null ? 0 : key.ImageOffsetY;

            string effectiveMedia = (isStateActive && key.HasActiveImage)
                ? key.ActiveImagePath
                : picture;

            string effectiveFit = (isStateActive && key.HasActiveImage)
                ? key.ActiveImageFitMode
                : fit;

            int effectiveScale = (isStateActive && key.HasActiveImage)
                ? key.ActiveImageScale
                : zoom;

            int effectiveOffX = (isStateActive && key.HasActiveImage)
                ? key.ActiveImageOffsetX
                : panX;

            int effectiveOffY = (isStateActive && key.HasActiveImage)
                ? key.ActiveImageOffsetY
                : panY;

            if (MediaValidationService.IsAnimatedOrVideo(effectiveMedia))
            {
                _animatedKeyRenderer.PlayMedia(key.Index, effectiveMedia, 10, effectiveFit, effectiveScale, effectiveOffX, effectiveOffY);
                return;
            }

            var motion = MotionFor(key);
            if (motion == MasterHub.Core.Profiles.KeyMotionKind.None) _animatedKeyRenderer.StopAnimation(key.Index);

            // T-12: a rule that holds may replace the label; "{cpu}"-style tokens are filled in every label
            string? stateTitle = state == null ? null
                : KeyItemViewModel.NotEmpty(FillTokens(state.Title)) ?? KeyItemViewModel.NotEmpty(FillTokens(key.CustomTitle))
                  ?? (state.Action == DeckActionType.None && statePicture == null ? (key.StateIndex % key.MultiState.States.Count + 1).ToString() : null);
            string? baseTitle = key.AppliedLook.Title ?? key.AppStatusTitle ?? key.TimerTitleOverride ?? (state == null ? FillTokens(key.LabelTitle) : stateTitle);
            if (key.TimerClock != null) baseTitle = "";   // the clock face stands there
            string? baseSubtitle = key.AppliedLook.Subtitle ?? key.AppStatusSubtitle ?? KeyItemViewModel.NotEmpty(FillTokens(state?.Subtitle)) ?? FillTokens(key.GetEffectiveSubtitle());
            // a state without its own label looks like its action (icon and name)
            var drawnAction = state is { Action: not DeckActionType.None } ? state.Action : key.AssignedAction;
            string? activeTitle = FillTokens(key.ActiveCustomTitle);
            string? activeSubtitle = FillTokens(key.ActiveCustomSubtitle);
            // nothing was set for the switched-on state: the key keeps its label (with a picture of its own, no text is meant)
            if (string.IsNullOrEmpty(activeTitle) && string.IsNullOrEmpty(activeSubtitle) && !key.HasActiveImage) activeTitle = activeSubtitle = null;

            string? effectiveTitle = isStateActive
                ? (!string.IsNullOrEmpty(activeTitle) ? activeTitle : baseTitle)
                : baseTitle;

            string? effectiveSubtitle = isStateActive
                ? (!string.IsNullOrEmpty(activeSubtitle) ? activeSubtitle : baseSubtitle)
                : baseSubtitle;

            byte[] RenderCustom() => ButtonImageRenderer.RenderCustomKeyJpeg(
                    drawnAction,
                    key.Number,
                    effectiveTitle,
                    effectiveSubtitle,
                    key.RenderBackgroundHex,
                    key.RenderTextColorHex,
                    picture,
                    key.FontFamily,
                    key.FontSize,
                    key.IsPressed,
                    key.ActiveImagePath,
                    isToggled,
                    key.RenderSubtitleColorHex,
                    key.IsBold,
                    key.IsItalic,
                    key.IsStrikeThrough,
                    activeTitle,
                    activeSubtitle,
                    key.ActiveBackgroundColorHex,
                    key.ActiveTextColorHex,
                    key.ActiveSubtitleColorHex,
                    fit,
                    zoom,
                    panX,
                    panY,
                    key.ActiveImageFitMode,
                    key.ActiveImageScale,
                    key.ActiveImageOffsetX,
                    key.ActiveImageOffsetY,
                    key.IsTextWrappingEnabled,
                    titleFontFamily: key.TitleFontFamily,
                    titleFontSize: key.TitleFontSize,
                    titleIsBold: key.TitleIsBold,
                    titleIsItalic: key.TitleIsItalic,
                    titleIsStrikeThrough: key.TitleIsStrikeThrough,
                    titleIsTextWrappingEnabled: key.TitleIsTextWrappingEnabled,
                    titleAlignment: key.TitleAlignment,
                    titleVerticalPosition: key.TitleVerticalPosition,
                    titleOffsetX: key.TitleOffsetX,
                    titleOffsetY: key.TitleOffsetY,
                    subtitleFontFamily: key.SubtitleFontFamily,
                    subtitleFontSize: key.SubtitleFontSize,
                    subtitleIsBold: key.SubtitleIsBold,
                    subtitleIsItalic: key.SubtitleIsItalic,
                    subtitleIsStrikeThrough: key.SubtitleIsStrikeThrough,
                    subtitleIsTextWrappingEnabled: key.SubtitleIsTextWrappingEnabled,
                    subtitleAlignment: key.SubtitleAlignment,
                    subtitleVerticalPosition: key.SubtitleVerticalPosition,
                    subtitleOffsetX: key.SubtitleOffsetX,
                    subtitleOffsetY: key.SubtitleOffsetY,
                    style: key.ToStyle(),
                    leavesRoomForRing: key.TimerRing != null);

            byte[] jpeg;
            if (key.AssignedAction == DeckActionType.StreamDeckPluginAction)
            {
                jpeg = ButtonImageRenderer.RenderStreamDeckKeyJpeg(
                    pluginImageJpeg: key.PluginDynamicImageBytes,
                    title: effectiveTitle,
                    fallbackImagePath: !string.IsNullOrEmpty(key.PluginStateImagePath) ? key.PluginStateImagePath : key.ImagePath,
                    isPressed: key.IsPressed,
                    fontFamily: !string.IsNullOrWhiteSpace(key.TitleFontFamily) ? key.TitleFontFamily : key.FontFamily,
                    fontSize: key.TitleFontSize > 0 ? key.TitleFontSize : key.FontSize,
                    isBold: key.TitleIsBold,
                    isItalic: key.TitleIsItalic,
                    textColorHex: key.TextColorHex,
                    isAlert: key.IsStreamDeckAlert,
                    isOk: key.IsStreamDeckOk,
                    isTextWrappingEnabled: key.TitleIsTextWrappingEnabled,
                    offsetX: key.TitleOffsetX,
                    offsetY: key.TitleOffsetY);
            }
            else
            {
                jpeg = RenderCustom();
            }
            jpeg = WithTimerMarks(jpeg, key);   // T-13

            if (IsPanelComposed && _panorama != null)
            {
                // on a wallpaper deck the key adds only its own text and icon; the compositor sends the whole panel
                _panorama.SetOverlay(key.Index, PanoramaOverlayFor(key, jpeg, RenderCustom));
                return;
            }

            if (key.LastActionFailed) jpeg = ButtonImageRenderer.WithFailureCorner(jpeg); // T-07: red corner until a press succeeds

            if (motion != MasterHub.Core.Profiles.KeyMotionKind.None && sendToHardware)
            {
                PlayMotion(key, jpeg, motion);   // sends the frames itself
                return;
            }

            if (!_isUiSuspended)
            {
                key.SetRenderedJpeg(jpeg);
            }

            if (sendToHardware)
            {
                _deviceService.SetKeyImage(key.Index, jpeg);
            }
        }
        catch
        {
            // Bezpieczne tłumienie wyjątków renderowania przy nieprawidłowych parametrach
        }
    }
}
