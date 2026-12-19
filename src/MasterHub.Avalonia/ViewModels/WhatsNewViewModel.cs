using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Localization;
using MasterHub.Core.Updates;

namespace MasterHub.Avalonia.ViewModels;

/// <summary>One heading of a release in the "What's new" window.</summary>
public sealed record WhatsNewGroupViewModel(string Title, IReadOnlyList<string> Items);

/// <summary>One release in the "What's new" window.</summary>
public sealed record WhatsNewReleaseViewModel(string Header, string Intro, IReadOnlyList<WhatsNewGroupViewModel> Groups)
{
    public bool HasIntro => Intro.Length > 0;
}

/// <summary>
/// The "What's new" window (T-32): what changed since the version the user last saw, read from the changelog built into the program.
/// The notes are in English, like the changelog itself.
/// </summary>
public sealed partial class WhatsNewViewModel : ObservableObject
{
    public WhatsNewViewModel(IReadOnlyList<ChangelogEntry> releases)
    {
        Releases = releases.Select(r => new WhatsNewReleaseViewModel(
            r.Date.Length > 0 ? $"{r.Version} · {r.Date}" : r.Version.ToString(),
            r.Intro,
            r.Groups.Select(g => new WhatsNewGroupViewModel(g.Title, g.Items)).ToList())).ToList();

        string version = releases.Count > 0 ? releases[0].Version.ToString() : "";
        Title = string.Format(LocalizationService.Instance.GetString("WhatsNew_Title", "What's new in {0}"), version);
    }

    public string Title { get; }
    public IReadOnlyList<WhatsNewReleaseViewModel> Releases { get; }

    /// <summary>Set by the window: closes it.</summary>
    public Action? RequestClose { get; set; }

    [RelayCommand]
    private void Close() => RequestClose?.Invoke();
}
