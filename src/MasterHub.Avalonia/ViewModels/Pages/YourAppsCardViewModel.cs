using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Avalonia.ViewModels.Canvas;
using MasterHub.Core.Localization;
using MasterHub.Core.Status;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>One program that reports its status.</summary>
public sealed record YourAppRow(string Source, string Name, string Summary, string Detail, string Updated);

/// <summary>Settings → Your apps (T-25): who reports a status now, a key for it, and how a script reports one.</summary>
public sealed partial class YourAppsCardViewModel : ObservableObject, IDisposable
{
    private readonly IStatusBoard _board;
    private readonly Func<string, int?> _putOnKey;
    private readonly string _cliPath;
    private int _pending;

    public YourAppsCardViewModel(IStatusBoard board, Func<string, int?> putOnKey, string? cliPath = null)
    {
        _board = board;
        _putOnKey = putOnKey;
        _cliPath = cliPath ?? Path.Combine(AppContext.BaseDirectory, "masterhub-cli.exe");
        _board.Changed += OnBoardChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    public ObservableCollection<YourAppRow> Apps { get; } = new();

    public bool IsEmpty => Apps.Count == 0;

    [ObservableProperty]
    private string _status = "";

    /// <summary>The view puts a text on the clipboard (a view model has no clipboard).</summary>
    public Func<string, Task>? CopyText { get; set; }

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);

    private void OnLanguageChanged(string language) => OnBoardChanged();

    // reports can come in bursts and from any thread: one refresh is queued at a time
    private void OnBoardChanged()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 0) Dispatcher.UIThread.Post(Refresh);
    }

    public void Refresh()
    {
        Interlocked.Exchange(ref _pending, 0);
        var rows = _board.Items.GroupBy(i => i.Source, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(Row)
            .ToList();

        Apps.Clear();
        foreach (var row in rows) Apps.Add(row);
        OnPropertyChanged(nameof(IsEmpty));
    }

    private static YourAppRow Row(IGrouping<string, StatusItem> app)
    {
        var ordered = app.OrderBy(i => StatusBoard.Rank(i.State)).ThenByDescending(i => i.UpdatedAt).ToList();
        string summary = string.Join(", ", ordered.GroupBy(i => i.State)
            .Select(s => $"{CanvasViewModel.StateSymbol(s.Key)} {CanvasViewModel.StateText(s.Key)} · {s.Count()}"));
        var first = ordered[0];
        string detail = string.Join(" – ", new[] { first.Label ?? first.Id, first.Text ?? "" }.Where(t => t.Length > 0));
        string name = string.Equals(app.Key, AgentTracker.Source, StringComparison.OrdinalIgnoreCase) ? "Claude Code" : app.Key;
        return new YourAppRow(app.Key, name, summary, detail, app.Max(i => i.UpdatedAt).ToLocalTime().ToString("t"));
    }

    [RelayCommand]
    private void PutOnKey(YourAppRow? row)
    {
        if (row == null) return;
        int? number = _putOnKey(row.Source);
        Status = number is { } n
            ? string.Format(Text("YourApps_Placed", "Key {0} now shows \"{1}\"."), n, row.Name)
            : Text("YourApps_NoFreeKey", "There is no free key on this page.");
    }

    [RelayCommand]
    private void Clear(YourAppRow? row)
    {
        if (row == null) return;
        _board.RemoveSource(row.Source);
        Refresh();
    }

    [RelayCommand]
    private async Task CopyExampleAsync()
    {
        if (!File.Exists(_cliPath)) { Status = Text("Claude_NoCli", "masterhub-cli.exe was not found."); return; }
        if (CopyText == null) return;
        await CopyText($"& \"{_cliPath}\" app-state build working --label \"My build\"");
        Status = Text("YourApps_Copied", "Copied. Run it in PowerShell while MasterHub is running.");
    }

    public void Dispose()
    {
        _board.Changed -= OnBoardChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }
}
