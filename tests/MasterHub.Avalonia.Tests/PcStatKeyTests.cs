using Avalonia.Headless.XUnit;
using MasterHub.Avalonia.ViewModels;
using MasterHub.Core.Actions;
using MasterHub.Core.LiveValues;
using MasterHub.Core.Monitoring;
using MasterHub.Core.Profiles;

namespace MasterHub.UiTests;

/// <summary>A live value of this computer on keys and on the dial: what the monitor has to sample, and what the editor suggests.</summary>
public class PcStatKeyTests
{
    [AvaloniaFact]
    public async Task TheMonitor_SamplesWhatKeysAndTheDialShow_AndNothingElse()
    {
        var (service, monitor) = LiveProxy<ISystemMonitorService>.Create();
        using var live = new LiveValueService(computer: new PcStatReader(service).ReadAsync);
        using var rig = new DeckRig(liveValues: live);
        MonitorMetrics Asked() => (MonitorMetrics)rig.Monitor.Calls.Last(c => c.Name == "set_RequiredMetrics").Args[0]!;
        var load = new LiveValueSettings { Kind = LiveValueSourceKind.Computer };
        rig.Pick(rig.Save("PC", new[] { new KeyAssignmentModel { Index = 0, Action = DeckActionType.LiveValue, LiveValue = load } }));
        DeckRig.Pump();
        Assert.Equal(MonitorMetrics.Cpu, Asked());

        monitor.Values["CpuUsagePercent"] = 37f;
        await live.RefreshNowAsync(rig.Key(0).LiveSettings);
        Assert.True(DeckRig.PumpUntil(() => rig.Key(0).LiveValueText == "37%"), rig.Key(0).LiveValueText);

        var editor = rig.Key(0).LiveEditor;
        editor.SelectedPcStat = editor.PcStats.First(s => s.Stat == PcStat.DiskWrite);
        DeckRig.Pump();
        Assert.Equal(MonitorMetrics.Disk, Asked());

        var dial = rig.Canvas.Dial.LiveEditor;
        rig.Canvas.Dial.DisplayWidget = DialWidgets.LiveValue;
        dial.SelectedSource = dial.Sources.First(s => s.Kind == LiveValueSourceKind.Computer);
        dial.SelectedPcStat = dial.PcStats.First(s => s.Stat == PcStat.MemoryLoad);
        DeckRig.Pump();
        Assert.Equal(MonitorMetrics.Disk, Asked());   // no dial is connected

        rig.Deck.Values["IsDialConnected"] = true;
        rig.Canvas.UpdateMonitoringDemand();
        Assert.Equal(MonitorMetrics.Disk | MonitorMetrics.Ram, Asked());
    }

    [AvaloniaFact]
    public void TheEditor_SuggestsWhatFits_AndKeepsWhatTheUserSet()
    {
        var key = new KeyItemViewModel { Index = 0, AssignedAction = DeckActionType.LiveValue };
        var editor = key.LiveEditor;
        void Stat(PcStat stat) => editor.SelectedPcStat = editor.PcStats.First(s => s.Stat == stat);
        editor.SelectedSource = editor.Sources.First(s => s.Kind == LiveValueSourceKind.Computer);
        Assert.Equal((2, "", "100", false), (editor.RefreshSeconds, editor.AlertAtText, editor.MaximumText, editor.ShowsDrive));

        Stat(PcStat.CpuTemperature);
        Assert.Equal(("80", "90", "100"), (editor.WarnAtText, editor.AlertAtText, editor.MaximumText));
        Stat(PcStat.DriveFree);
        Assert.Equal((60, 10, "20", "5", "", false, true), (editor.RefreshSeconds, editor.ShortestRefresh, editor.WarnAtText, editor.AlertAtText, editor.MaximumText, editor.WorseWhenHigher, editor.ShowsDrive));
        editor.Drive = "D:";
        Assert.Equal("D:", key.ToLiveModel()!.Drive);
        Shot.Render(new MasterHub.Avalonia.Views.Inspector.LiveValueEditorView { DataContext = editor }, "live_pc", 360, 440);

        editor.WarnAtText = "50";
        editor.RefreshSeconds = 30;
        Stat(PcStat.GpuLoad);
        Assert.Equal((30, "50", "5"), (editor.RefreshSeconds, editor.WarnAtText, editor.AlertAtText));
    }
}
