using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Avalonia.ViewModels.Inspector;
using MasterHub.Avalonia.Views.Canvas;
using MasterHub.Avalonia.Views.Inspector;
using MasterHub.Core.Notices;
using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Actions;
using MasterHub.Core.Audio;
using MasterHub.Core.Integrations.Discord;
using MasterHub.Core.Integrations.JetKvm;
using MasterHub.Core.Integrations.Kick;
using MasterHub.Core.Integrations.Obs;
using MasterHub.Core.Integrations.Spotify;
using MasterHub.Core.Integrations.Streamlabs;
using MasterHub.Core.Integrations.Teams;
using MasterHub.Core.Integrations.Twitch;
using MasterHub.Core.Integrations.Vlc;
using MasterHub.Core.Integrations.Voicemod;
using MasterHub.Core.Integrations.YouTube;
using MasterHub.Core.Media;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;
using MasterHub.Core.Razer;
using MasterHub.Core.Rendering;
using MasterHub.Core.Security;
using MasterHub.Core.SystemControl;
using MasterHub.Core.Wooting;
using MasterHub.Avalonia.Services;

namespace MasterHub.UiTests;

/// <summary>T-21 e: several keys selected and changed at once, on the real Studio view model (stub services).</summary>
public sealed class MultiKeyEditTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mh_multi_ui_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private static T F<T>() where T : class => EmptyProxy<T>.Create();

    private (CanvasViewModel Canvas, ProfileService Profiles) Create()
    {
        var profiles = new ProfileService(_dir, new SecretProtectionService());
        var canvas = new CanvasViewModel(F<IMasterHubDeviceService>(), F<IKeyRenderer>(), F<IAnimatedKeyRenderer>(), F<ISystemControlService>(),
            F<IAudioService>(), F<IRazerService>(), F<IWootingService>(), F<ISystemMonitorService>(), F<INowPlayingService>(),
            F<IObsService>(), F<IDiscordService>(), F<ITeamsService>(), F<ITwitchService>(), F<IKickService>(), F<IJetKvmService>(),
            F<ISpotifyService>(), F<IVlcService>(), F<IVoicemodService>(), F<IYouTubeService>(), F<IStreamlabsService>(), profiles);
        canvas.ApplyProfile(profiles.GetActiveProfile());
        return (canvas, profiles);
    }

    private static void Give(CanvasViewModel canvas, int index, DeckActionType action, string title, string background = "#000000")
    {
        canvas.Keys[index].AssignedAction = action;
        canvas.Keys[index].CustomTitle = title;
        canvas.Keys[index].BackgroundColorHex = background;
    }

    private static string Selected(CanvasViewModel canvas) => string.Join(",", canvas.SelectedKeys.Select(k => k.Index));

    private static void SelectOnly(CanvasViewModel canvas, params int[] keys)
    {
        canvas.SelectKey(canvas.Keys[keys[0]]);
        foreach (int i in keys.Skip(1)) canvas.ToggleKeySelection(canvas.Keys[i]);
    }

    [AvaloniaFact]
    public void CtrlClick_AddsAndTakesAway_AndAFirstKeyIsAlwaysLeft()
    {
        var (canvas, _) = Create();
        SelectOnly(canvas, 2, 5, 9);
        Assert.Equal("2,5,9", Selected(canvas));
        Assert.True(canvas.IsMultiSelection);
        Assert.False(canvas.IsSingleKeySelected);

        canvas.ToggleKeySelection(canvas.Keys[2]);   // the first one goes: another takes its place
        Assert.Equal("5,9", Selected(canvas));
        Assert.Same(canvas.Keys[5], canvas.SelectedKey);

        canvas.ToggleKeySelection(canvas.Keys[9]);
        Assert.True(canvas.IsSingleKeySelected);

        canvas.ToggleKeySelection(canvas.Keys[5]);
        Assert.False(canvas.IsKeySelected);
        Assert.Null(canvas.SelectedElement);
    }

    [AvaloniaFact]
    public void ShiftClick_TakesARectangle_CtrlA_All_AndAPlainClickOne()
    {
        var (canvas, _) = Create();
        canvas.SelectKey(canvas.Keys[1]);
        canvas.SelectKeysTo(canvas.Keys[7]);
        Assert.Equal("1,2,6,7", Selected(canvas));
        canvas.SelectKeysTo(canvas.Keys[2]);         // still from the first key
        Assert.Equal("1,2", Selected(canvas));

        canvas.SelectAllKeys();
        Assert.Equal(15, canvas.SelectedKeys.Count);
        Assert.Same(canvas.Keys[1], canvas.SelectedKey);

        canvas.SelectKey(canvas.Keys[4]);
        Assert.Equal("4", Selected(canvas));
    }

    [AvaloniaFact]
    public void OneCopiedKey_IsPastedOnAllSelected_AsOneUndoStep()
    {
        var (canvas, _) = Create();
        Give(canvas, 0, DeckActionType.MediaNext, "Next");
        canvas.CopyKey(canvas.Keys[0]);
        SelectOnly(canvas, 3, 4, 8);

        canvas.PasteKey();
        Assert.All(new[] { 3, 4, 8 }, i => Assert.Equal(DeckActionType.MediaNext, canvas.Keys[i].AssignedAction));
        Assert.Equal("3,4,8", Selected(canvas));

        canvas.UndoEdit();
        Assert.All(new[] { 3, 4, 8 }, i => Assert.Equal(DeckActionType.None, canvas.Keys[i].AssignedAction));
        Assert.Equal("3,4,8", Selected(canvas));
        Assert.False(canvas.CanUndoEdit);
    }

    [AvaloniaFact]
    public void AGroup_IsPastedInItsShape_WithoutItsEmptyKeys_AndSaysWhatDidNotFit()
    {
        var (canvas, _) = Create();
        for (int i = 0; i < 15; i++) canvas.ClearKey(canvas.Keys[i]);
        Give(canvas, 0, DeckActionType.MediaPlayPause, "A");
        Give(canvas, 6, DeckActionType.MediaNext, "B");
        Give(canvas, 8, DeckActionType.MediaStop, "Stays");
        SelectOnly(canvas, 0, 1, 6);
        canvas.CopyKey();

        canvas.PasteKey(canvas.Keys[7]);             // 0 -> 7, 6 -> 13; the empty 1 does not wipe 8
        Assert.Equal("A", canvas.Keys[7].CustomTitle);
        Assert.Equal("B", canvas.Keys[13].CustomTitle);
        Assert.Equal("Stays", canvas.Keys[8].CustomTitle);
        Assert.Equal("7,13", Selected(canvas));

        var center = new NoticeCenter();
        canvas.Notices = center;
        canvas.PasteKey(canvas.Keys[4]);
        Assert.Equal("A", canvas.Keys[4].CustomTitle);
        Assert.Contains(center.Current, n => n.Key == "pastefit");
    }

    [AvaloniaFact]
    public void CutAndClear_WorkOnAllSelected_ButAKeyOutsideTheSelectionIsItsOwn()
    {
        var (canvas, _) = Create();
        foreach (int i in new[] { 1, 2, 3 }) Give(canvas, i, DeckActionType.MediaNext, "K" + i);

        SelectOnly(canvas, 1, 2);
        canvas.ClearKey(canvas.Keys[3]);
        Assert.Equal(DeckActionType.MediaNext, canvas.Keys[1].AssignedAction);
        Assert.Equal(DeckActionType.None, canvas.Keys[3].AssignedAction);

        SelectOnly(canvas, 1, 2);
        canvas.CutKey();
        Assert.All(new[] { 1, 2 }, i => Assert.Equal(DeckActionType.None, canvas.Keys[i].AssignedAction));

        canvas.PasteKey(canvas.Keys[10]);
        Assert.Equal("K1", canvas.Keys[10].CustomTitle);
        Assert.Equal("K2", canvas.Keys[11].CustomTitle);
    }

    [AvaloniaFact]
    public void AChangedLook_GoesToAllSelected_TheRestOfEachKeyStays_AndADragIsOneUndoStep()
    {
        var (canvas, profiles) = Create();
        Give(canvas, 1, DeckActionType.MediaNext, "One", "#110000");
        Give(canvas, 2, DeckActionType.MediaStop, "Two", "#220000");
        Give(canvas, 3, DeckActionType.MediaStop, "Three", "#330000");
        SelectOnly(canvas, 1, 2);

        foreach (byte blue in new byte[] { 50, 100, 200 })
        {
            canvas.MultiEdit.Background = Color.FromRgb(0, 0, blue);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal("#0000C8", canvas.Keys[1].BackgroundColorHex);
        Assert.Equal("#0000C8", canvas.Keys[2].BackgroundColorHex);
        Assert.Equal("#330000", canvas.Keys[3].BackgroundColorHex);
        Assert.Equal("Two", canvas.Keys[2].CustomTitle);
        Assert.Equal(DeckActionType.MediaStop, canvas.Keys[2].AssignedAction);

        canvas.MultiEdit.HasFrame = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(canvas.Keys[2].HasFrame);

        canvas.UndoEdit();                           // the frame
        Assert.False(canvas.Keys[2].HasFrame);
        Assert.Equal("#0000C8", canvas.Keys[2].BackgroundColorHex);
        canvas.UndoEdit();                           // the whole drag
        Assert.Equal("#110000", canvas.Keys[1].BackgroundColorHex);
        Assert.Equal("#220000", canvas.Keys[2].BackgroundColorHex);
        Assert.Equal("#220000", profiles.GetActiveProfile().Keys.Single(k => k.Index == 2).BackgroundColorHex);
    }

    [AvaloniaFact]
    public void AChangeThatStillWaits_LandsOnTheKeysItWasMeantFor()
    {
        var (canvas, _) = Create();
        SelectOnly(canvas, 1, 2);
        canvas.MultiEdit.Background = Colors.Red;
        SelectOnly(canvas, 5, 6);                    // before the UI thread got to it
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("#FF0000", canvas.Keys[2].BackgroundColorHex);
        Assert.NotEqual("#FF0000", canvas.Keys[5].BackgroundColorHex);
    }

    [AvaloniaFact]
    public void SpreadLook_GivesTheFirstKeysLook_AndKeepsActions()
    {
        var (canvas, _) = Create();
        Give(canvas, 6, DeckActionType.MediaNext, "Six", "#00AA00");
        Give(canvas, 2, DeckActionType.MediaStop, "Two", "#220000");
        SelectOnly(canvas, 6, 2);

        canvas.MultiEdit.SpreadLookCommand.Execute(null);

        Assert.Equal("#00AA00", canvas.Keys[2].BackgroundColorHex);
        Assert.Equal("Two", canvas.Keys[2].CustomTitle);
        Assert.Same(canvas.Keys[6], canvas.SelectedKey);
        Assert.Equal("2,6", Selected(canvas));
    }

    [AvaloniaFact]
    public void ClicksOnTheKeys_SelectSeveral_AndDoNotRunThem()
    {
        var (canvas, _) = Create();
        Give(canvas, 0, DeckActionType.NextPage, "Next page");   // a fast second plain click would turn the page
        var window = new Window { Width = 700, Height = 460, Content = new KeysModuleView { DataContext = canvas } };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        void Click(int key, RawInputModifiers modifiers = RawInputModifiers.None, MouseButton button = MouseButton.Left)
        {
            var view = window.GetVisualDescendants().OfType<KeyItemView>().Single(v => ReferenceEquals(v.DataContext, canvas.Keys[key]));
            var at = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, button, modifiers);
            window.MouseUp(at, button, modifiers);
            Dispatcher.UIThread.RunJobs();
        }

        Click(0);
        Click(6, RawInputModifiers.Shift);
        Assert.Equal("0,1,5,6", Selected(canvas));
        Click(5, RawInputModifiers.Control);
        Click(12, RawInputModifiers.Control);
        Assert.Equal("0,1,6,12", Selected(canvas));
        Click(0, RawInputModifiers.Control);
        Click(0, RawInputModifiers.Control);
        Assert.Equal("0,1,6,12", Selected(canvas));
        Assert.Equal(0, canvas.CurrentPageIndex);

        Click(6, button: MouseButton.Right);         // the menu is for all of them
        Assert.Equal("0,1,6,12", Selected(canvas));
        foreach (var menu in window.GetVisualDescendants().OfType<Border>().Select(x => x.ContextMenu).OfType<ContextMenu>()) menu.Close();
        Dispatcher.UIThread.RunJobs();               // an open menu takes the next click for itself
        Click(3, button: MouseButton.Right);         // ... on another key only for that one
        Assert.Equal("3", Selected(canvas));
        window.Close();
    }

    [AvaloniaFact]
    public void TheInspector_HidesTheActions_WhileSeveralAreSelected()
    {
        var (canvas, _) = Create();
        using var inspector = new InspectorViewModel(new DeviceHeaderViewModel(F<IMasterHubDeviceService>()), new ActionLibraryViewModel(), canvas);
        canvas.SelectKey(canvas.Keys[1]);
        Assert.True(inspector.IsActionLibraryVisible);

        canvas.ToggleKeySelection(canvas.Keys[2]);
        Assert.False(inspector.IsActionLibraryVisible);
        Assert.Equal(1, inspector.SelectedTabIndex);

        canvas.ToggleKeySelection(canvas.Keys[2]);
        Assert.True(inspector.IsActionLibraryVisible);
    }

    [AvaloniaFact]
    public void ShowingThePanel_ChangesNothing()
    {
        var (canvas, _) = Create();
        Give(canvas, 1, DeckActionType.MediaNext, "One", "#80102030");   // see-through: the picker has no alpha
        Give(canvas, 2, DeckActionType.MediaStop, "Two", "#445566");
        Give(canvas, 3, DeckActionType.MediaStop, "Three", "#778899");
        SelectOnly(canvas, 1, 2);

        Shot.Render(new MultiKeyInspectorView { DataContext = canvas.MultiEdit }, "inspector_multikey", 340, 420, _ =>
        {
            canvas.ToggleKeySelection(canvas.Keys[1]);
            canvas.ToggleKeySelection(canvas.Keys[3]);
        });

        Assert.Equal("#80102030", canvas.Keys[1].BackgroundColorHex);
        Assert.Equal("#445566", canvas.Keys[2].BackgroundColorHex);
        Assert.Equal("#778899", canvas.Keys[3].BackgroundColorHex);
        Assert.False(canvas.CanUndoEdit);
    }
}
