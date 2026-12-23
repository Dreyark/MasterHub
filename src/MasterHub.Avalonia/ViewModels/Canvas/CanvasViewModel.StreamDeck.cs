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
using MasterHub.Core.Integrations.YouTube;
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

    /// <summary>The profile and the page (or folder) the plugin keys on the deck belong to: the same place on another page is another key.</summary>
    private string _streamDeckScope = "";

    private void EnterStreamDeckScope(ProfileModel profile)
    {
        string? page = CurrentPageIndex >= 0 && CurrentPageIndex < (profile.Pages?.Count ?? 0) ? profile.Pages![CurrentPageIndex].Id : null;
        _streamDeckScope = $"{profile.Id}|{(IsInsideFolder ? $"folder:{CurrentFolderId}" : $"page:{page}")}";
        if (_streamDeckPluginHost != null) _streamDeckPluginHost.KeyScope = _streamDeckScope;
    }

    /// <summary>Names one plugin key: what a plugin sent for it (picture, title, state) is not shown on another one.</summary>
    private string StreamDeckInstanceOf(KeyItemViewModel key) =>
        key.AssignedAction != DeckActionType.StreamDeckPluginAction ? "" : $"{_streamDeckScope}|{key.StreamDeckPluginUuid}|{key.StreamDeckActionUuid}";

    /// <summary>A plugin action was just put on a key: it starts without the title, picture and settings of the one that was there before.</summary>
    public void BeginStreamDeckKey(KeyItemViewModel key)
    {
        key.ShowPluginInstance("");
        key.ShowPluginInstance(StreamDeckInstanceOf(key));
        _streamDeckPluginHost?.ForgetKey(key.Index, key.StreamDeckPluginUuid, key.StreamDeckActionUuid);
    }

    public async Task SendStreamDeckWillAppearAsync(KeyItemViewModel key)
    {
        if (_streamDeckPluginHost == null || string.IsNullOrEmpty(key.StreamDeckPluginUuid)) return;

        string instance = StreamDeckInstanceOf(key);
        await _streamDeckPluginHost.StartPluginAsync(key.StreamDeckPluginUuid);
        if (instance != StreamDeckInstanceOf(key)) return;   // starting the plugin took a while and the deck shows something else by now

        await _streamDeckPluginHost.SendWillAppearAsync(key.Index, key.StreamDeckPluginUuid, key.StreamDeckActionUuid, key.StreamDeckSettingsJson);
    }

    /// <summary>Runs what a plugin asked for one of its keys on the UI thread, unless that key has left the deck by then.</summary>
    private void OnPluginKey(int keyIndex, Action<KeyItemViewModel> run)
    {
        int view = _pageRenderVersion;
        Dispatcher.UIThread.Post(() =>
        {
            if (view != _pageRenderVersion || keyIndex < 0 || keyIndex >= Keys.Count) return;
            var key = Keys[keyIndex];
            if (key.AssignedAction == DeckActionType.StreamDeckPluginAction) run(key);
        });
    }

    public async Task SendStreamDeckWillDisappearAsync(int keyIndex, string pluginUuid, string actionUuid)
    {
        if (_streamDeckPluginHost == null || string.IsNullOrEmpty(pluginUuid)) return;
        await _streamDeckPluginHost.SendWillDisappearAsync(keyIndex, pluginUuid, actionUuid);
    }

    private void OnHomeAssistantEntityStateChanged(object? sender, HomeAssistantEntityModel entity)
    {
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var key in Keys)
            {
                if ((key.AssignedAction is DeckActionType.HomeAssistantToggle or
                                           DeckActionType.HomeAssistantTurnOn or
                                           DeckActionType.HomeAssistantTurnOff) &&
                    string.Equals(key.ActionParameter, entity.EntityId, StringComparison.OrdinalIgnoreCase))
                {
                    key.IsActiveToggleState = entity.IsOn;
                    RenderKeyVisual(key, sendToHardware: true);
                }
            }
        });
    }

    private void OnStreamDeckKeyImageUpdated(int keyIndex, byte[] jpegBytes)
    {
        OnPluginKey(keyIndex, key =>
        {
            key.SetPluginDynamicImage(jpegBytes);
            RenderKeyVisual(key, sendToHardware: true);
        });
    }

    /// <summary>The plugin's own title is shown, but never saved: a title the user typed stays the user's (<see cref="KeyItemViewModel.LabelTitle"/>).</summary>
    private void OnStreamDeckKeyTitleUpdated(int keyIndex, string? title)
    {
        OnPluginKey(keyIndex, key =>
        {
            if (key.PluginTitle == title) return;
            key.PluginTitle = title;
            RenderKeyVisual(key, sendToHardware: true);
        });
    }

    private void OnStreamDeckKeyStateUpdated(int keyIndex, int state)
    {
        OnPluginKey(keyIndex, key =>
        {
            // T-31 d: any number of states – each with its own manifest picture
            key.PluginStateIndex = state;
            key.PluginStateImagePath = _streamDeckPluginHost?.GetStateImagePath(keyIndex);
            key.IsActiveToggleState = (state != 0);
            RenderKeyVisual(key, sendToHardware: true);
        });
    }

    private void OnStreamDeckKeyAlertRequested(int keyIndex) => ShowForAMoment(keyIndex, (key, shown) => key.IsStreamDeckAlert = shown);

    private void OnStreamDeckKeyOkRequested(int keyIndex) => ShowForAMoment(keyIndex, (key, shown) => key.IsStreamDeckOk = shown);

    private void ShowForAMoment(int keyIndex, Action<KeyItemViewModel, bool> show)
    {
        OnPluginKey(keyIndex, key =>
        {
            show(key, true);
            RenderKeyVisual(key, sendToHardware: true);
            Task.Delay(1500).ContinueWith(_ => OnPluginKey(keyIndex, later =>
            {
                show(later, false);
                RenderKeyVisual(later, sendToHardware: true);
            }));
        });
    }

    private void OnStreamDeckKeySettingsUpdated(int keyIndex, string settingsJson)
    {
        OnPluginKey(keyIndex, key =>
        {
            key.StreamDeckSettingsJson = settingsJson;
            ScheduleAutoSave();
        });
    }

    private void OnStreamDeckSwitchToProfileRequested(string profileName)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (string.IsNullOrWhiteSpace(profileName)) return;
            var targetProf = _profileService.GetAllProfiles().FirstOrDefault(p =>
                p.Id.Equals(profileName, StringComparison.OrdinalIgnoreCase) ||
                p.Name.Equals(profileName, StringComparison.OrdinalIgnoreCase));
            if (targetProf != null)
            {
                DeselectAll();
                _profileService.SetActiveProfile(targetProf.Id);
                SwitchToProfile(targetProf);
            }
        });
    }
}
