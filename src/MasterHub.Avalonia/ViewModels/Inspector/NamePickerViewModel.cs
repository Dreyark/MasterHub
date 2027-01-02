using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using MasterHub.Core.Integrations;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Inspector;

/// <summary>The list that opens next to a field for a name: scenes, sources, devices, playlists, voice channels.</summary>
public sealed class NamePickerViewModel : ObservableObject
{
    /// <summary>Longer than any program needs to answer; without an end the list would say "asking" forever.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private IReadOnlyList<NameChoice> _all = [];
    private IReadOnlyList<NameChoice> _results = [];
    private string _query = "", _status = "";
    private CancellationTokenSource? _asking;

    public string Query
    {
        get => _query;
        set { if (SetProperty(ref _query, value ?? "") && _asking == null) Filter(); }
    }

    public IReadOnlyList<NameChoice> Results { get => _results; private set => SetProperty(ref _results, value); }

    /// <summary>Why there is nothing to choose from; empty while there is.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Asks anew every time the list opens: scenes and devices come and go.</summary>
    public async Task LoadAsync(INameLists? lists, NameKind kind)
    {
        Stop();
        var asking = _asking = new CancellationTokenSource(Patience);
        string program = NameKinds.ProgramOf(kind);
        Query = "";
        Results = _all = [];
        Status = Text("Names_Asking", program);

        IReadOnlyList<NameChoice>? found = null;
        try { if (lists != null) found = await Task.Run(() => lists.ReadAsync(kind, asking.Token), asking.Token); }
        catch (Exception ex) { AppLog.Ignored(ex); }

        if (_asking != asking) return;   // closed or opened again meanwhile
        _asking = null;
        asking.Dispose();
        _all = found ?? [];
        if (_all.Count > 0) Filter();
        else Status = Text(found == null ? "Names_NotConnected" : "Names_None", program);
    }

    public void Stop()
    {
        var asking = _asking;
        _asking = null;
        asking?.Cancel();
        asking?.Dispose();
    }

    private void Filter()
    {
        if (_all.Count == 0) return;   // the reason stays

        var words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Results = words.Length == 0 ? _all : _all.Where(c => words.All(w =>
            c.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || c.Detail.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        Status = Results.Count == 0 ? LocalizationService.Instance.GetString("Names_NoMatch") : "";
    }

    private static string Text(string key, string program) => string.Format(LocalizationService.Instance.GetString(key), program);
}
