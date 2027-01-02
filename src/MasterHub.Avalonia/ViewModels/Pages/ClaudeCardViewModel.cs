using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MasterHub.Core.Api.Client;
using MasterHub.Core.Localization;

namespace MasterHub.Avalonia.ViewModels.Pages;

/// <summary>Settings → AI assistants (T-26): connects Claude to the MCP server of <c>masterhub-cli</c>.</summary>
public sealed partial class ClaudeCardViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<string>> _folders;
    private readonly string _cliPath;

    public ClaudeCardViewModel(Func<IReadOnlyList<string>>? folders = null, string? cliPath = null)
    {
        _folders = folders ?? (() => ClaudeDesktopConfig.Folders());
        _cliPath = cliPath ?? Path.Combine(AppContext.BaseDirectory, "masterhub-cli.exe");
    }

    [ObservableProperty]
    private string _status = "";

    /// <summary>The view puts a text on the clipboard (a view model has no clipboard).</summary>
    public Func<string, Task>? CopyText { get; set; }

    private static string Text(string key) => LocalizationService.Instance.GetString(key);

    [RelayCommand]
    private void ConnectDesktop()
    {
        if (TestCopy.IsOn) { Status = Text("Claude_NotInTestCopy"); return; }
        if (!File.Exists(_cliPath)) { Status = Text("Claude_NoCli"); return; }

        var folders = _folders();
        if (folders.Count == 0) { Status = Text("Claude_NotInstalled"); return; }

        // both installs can be present: each gets the entry, and the worst outcome is the one reported
        var results = folders.Select(f => (Folder: f, Result: ClaudeDesktopConfig.Connect(f, _cliPath))).ToList();
        var worst = results.OrderByDescending(r => (int)r.Result).First();
        var result = results.Any(r => r.Result == ClaudeConnectResult.Added) && worst.Result <= ClaudeConnectResult.AlreadyThere
            ? ClaudeConnectResult.Added
            : worst.Result;

        Status = result switch
        {
            ClaudeConnectResult.Added => Text("Claude_Added"),
            ClaudeConnectResult.AlreadyThere => Text("Claude_Already"),
            ClaudeConnectResult.NotInstalled => Text("Claude_NotInstalled"),
            ClaudeConnectResult.InvalidJson => string.Format(Text("Claude_Invalid"), worst.Folder),
            _ => string.Format(Text("Claude_WriteFailed"), worst.Folder)
        };
    }

    [RelayCommand]
    private async Task CopyCodeCommandAsync()
    {
        if (!File.Exists(_cliPath)) { Status = Text("Claude_NoCli"); return; }
        if (CopyText == null) return;
        await CopyText(ClaudeDesktopConfig.CodeCommand(_cliPath));
        Status = Text("Claude_Copied");
    }
}
