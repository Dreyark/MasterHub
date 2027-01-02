using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.Localization;
using MasterHub.Core.Models;
using MasterHub.Core.Profiles;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>The Diagnostics page (T-29): module test, self-checks, what happened to the hardware and the problem report.</summary>
public sealed partial class DiagnosticsPageViewModel : ObservableObject, IDisposable
{
    private readonly IDiagnosticsService _diagnostics;
    private readonly Func<ReportContext> _context;
    private readonly Action<Action> _post;
    private CancellationTokenSource? _test;
    private bool _disposed;

    /// <param name="context">What the report says about the app (version, settings, plugins).</param>
    /// <param name="post">How to get to the UI thread (tests run the action at once).</param>
    /// <param name="profiles">Where the switch for faster pictures is kept; without it the page does not offer it.</param>
    public DiagnosticsPageViewModel(IDiagnosticsService diagnostics, Func<ReportContext>? context = null, Action<Action>? post = null, IProfileService? profiles = null)
    {
        _profiles = profiles;
        _diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        _context = context ?? (() => new ReportContext("", [], []));
        _post = post ?? (work => Dispatcher.UIThread.Post(work));

        foreach (var module in new[]
        {
            MasterHubModuleType.BaseStation, MasterHubModuleType.KeyDeck15, MasterHubModuleType.Fader5,
            MasterHubModuleType.RollerDial, MasterHubModuleType.Knob3, MasterHubModuleType.DialDisplay
        })
        {
            Modules.Add(new DiagnosticsModuleViewModel(module));
        }

        _diagnostics.Journal.Changed += OnJournalChanged;
        _diagnostics.Input += OnInput;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    public ObservableCollection<DiagnosticsModuleViewModel> Modules { get; } = new();
    public ObservableCollection<DiagnosticsCheckViewModel> Checks { get; } = new();
    public ObservableCollection<string> Events { get; } = new();

    /// <summary>Called after a test so the app puts its pictures and lights back.</summary>
    public Action? RepaintDeck { get; set; }

    /// <summary>Restarts the silent module with this name.</summary>
    public Func<string, Task>? RestartModule { get; set; }

    [ObservableProperty]
    private string _testStatus = "";

    /// <summary>The last thing the user did on the deck: how a control is checked (the rollers have nothing else to test).</summary>
    [ObservableProperty]
    private string _lastInput = "";

    [ObservableProperty]
    private bool _isTesting;

    [ObservableProperty]
    private bool _isChecking;

    [ObservableProperty]
    private string _report = "";

    [ObservableProperty]
    private string _reportStatus = "";

    public bool HasEvents => Events.Count > 0;

    public bool HasReport => Report.Length > 0;

    partial void OnReportChanged(string value) => OnPropertyChanged(nameof(HasReport));

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    /// <summary>Reads which modules are there and the journal again.</summary>
    public void Refresh()
    {
        var statuses = _diagnostics.Hardware?.ModuleStatuses ?? [];
        foreach (var item in Modules)
        {
            var status = statuses.FirstOrDefault(s => s.Module == item.Module);
            item.IsConnected = status?.Connected == true;
            item.SilentName = item.IsConnected ? null : status?.SilentName;
            item.Status = item.IsConnected
                ? string.Format(Text("Diag_Connected", "Connected {0}"), ReportRedactor.ShortSerial(status!.Serial)).TrimEnd()
                : item.ShowRestart ? Text("Common_ModuleSilent", "Module not responding")
                : Text("Diag_NotConnected", "Not connected");
        }

        Events.Clear();
        foreach (var note in _diagnostics.Journal.Notes().Reverse()) Events.Add(Describe(note));
        OnPropertyChanged(nameof(HasEvents));
    }

    private static string Describe(JournalNote note)
    {
        string what = Text("Diag_Kind_" + note.Kind, note.Kind.ToString());
        string detail = note.Detail.Length == 0 ? "" : $" ({note.Detail})";
        string times = note.Count > 1 ? $" ×{note.Count}" : "";
        return $"{note.Last:HH:mm:ss}  {DiagnosticsModuleViewModel.NameOf(note.Module)}: {what}{detail}{times}";
    }

    private void OnJournalChanged() => _post(Refresh);

    private void OnInput(ControlInput input) => _post(() =>
    {
        string what = input.Kind switch
        {
            ControlInputKind.Pressed => Text("Diag_Input_Pressed", "pressed"),
            ControlInputKind.Released => Text("Diag_Input_Released", "released"),
            ControlInputKind.Position => input.Value + "%",
            _ => string.Format(Text("Diag_Input_Turned", "turned {0}"), input.Value > 0 ? "+" + input.Value : input.Value.ToString())
        };
        LastInput = string.Format(Text("Diag_LastInput", "Last input: {0}"),
            $"{DiagnosticsModuleViewModel.NameOf(input.Module)} {input.Index + 1}, {what}");
    });

    private void OnLanguageChanged(string _) => _post(() =>
    {
        foreach (var module in Modules) module.RefreshTexts();
        SpeedResult = "";
        Checks.Clear();   // their texts are in the old language; the next run writes them again
        Refresh();
    });

    [RelayCommand]
    public Task TestModuleAsync(DiagnosticsModuleViewModel? item) => item == null ? Task.CompletedTask : RunTestAsync(
        (hardware, token) => ModuleTest.RunAsync(hardware, item.Module,
            (step, number, total) => _post(() => TestStatus = string.Format(
                Text("Diag_TestRunning", "{0}: {1} ({2}/{3})"), item.Name, Text("Diag_Colour_" + step.Colour, step.Colour.ToString()), number, total)),
            token),
        () => string.Format(Text("Diag_TestDone", "{0}: test finished."), item.Name));

    /// <summary>The same picture as a whole and as 15 key pictures, by turns: with the right positions nothing moves (H-1).</summary>
    [RelayCommand]
    public Task TestPositionsAsync() => RunTestAsync(
        (hardware, token) => KeyPositionTest.RunAsync(hardware, step => _post(() => TestStatus = string.Format(
            step.Whole ? Text("Diag_PositionsWhole", "Positions {0}: one whole picture") : Text("Diag_PositionsKeys", "Positions {0}: 15 key pictures"),
            step.Set == 0 ? "A" : "B")), token),
        () => Text("Diag_PositionsDone", "Test finished. The right positions are those where nothing moved: A is what the app uses, B was measured on another deck."));

    private async Task RunTestAsync(Func<IDiagnosticsHardware, CancellationToken, Task<bool>> run, Func<string> doneText)
    {
        if (IsTesting || _diagnostics.Hardware is not { } hardware) return;

        _test = new CancellationTokenSource();
        var token = _test.Token;
        IsTesting = true;
        try
        {
            bool done = await Task.Run(() => run(hardware, token), token);
            TestStatus = done ? doneText() : Text("Diag_TestFailed", "The test could not run: the module is gone or the deck is asleep.");
        }
        catch (OperationCanceledException)
        {
            TestStatus = Text("Diag_TestStopped", "Test stopped.");
        }
        finally
        {
            IsTesting = false;
            _test.Dispose();
            _test = null;
            RepaintDeck?.Invoke();
        }
    }

    /// <summary>Restarts a module that does not answer (T-35 #7); the window does it and tells the result in a banner.</summary>
    [RelayCommand]
    public async Task RestartModuleAsync(DiagnosticsModuleViewModel? item)
    {
        if (item?.SilentName is not { } name || RestartModule is not { } restart) return;
        await restart(name);
        Refresh();
    }

    [RelayCommand]
    public void StopTest() => _test?.Cancel();

    [RelayCommand]
    public async Task ReadModuleAsync(DiagnosticsModuleViewModel? item)
    {
        if (item == null || _diagnostics.Hardware is not { } hardware) return;

        var reads = await Task.Run(() => hardware.ReadModule(item.Module));
        item.Reads = reads.Count == 0
            ? Text("Diag_NotConnected", "Not connected")
            : string.Join("\n", reads.Select(r => string.Format(Text("Diag_ReadResult", "{0}: {1} ({2} ms)"), r.Name, r.Value, r.Milliseconds)));
    }

    [RelayCommand]
    public async Task RunChecksAsync()
    {
        if (IsChecking) return;
        IsChecking = true;
        try
        {
            var results = await _diagnostics.RunChecksAsync();
            Checks.Clear();
            foreach (var check in results) Checks.Add(new DiagnosticsCheckViewModel(check));
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand]
    public async Task CreateReportAsync()
    {
        ReportStatus = "";
        try
        {
            Report = await _diagnostics.BuildReportAsync(_context());
        }
        catch (Exception ex)
        {
            ReportStatus = ex.Message;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _test?.Cancel();
        _diagnostics.Journal.Changed -= OnJournalChanged;
        _diagnostics.Input -= OnInput;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
