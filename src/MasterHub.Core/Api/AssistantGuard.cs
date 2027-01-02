using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MasterHub.Core.Actions;

namespace MasterHub.Core.Api;

/// <summary>What an AI assistant (the MCP server) may put on a key (T-26). It is enforced here, in code – never by a prompt.</summary>
/// <param name="MorePower">The user switched on "more power": the assistant may also use actions that call arbitrary services or open scripts.</param>
public sealed record AssistantLimits(bool MorePower = false)
{
    /// <summary>The header a client sends to say it is an assistant: <c>assistant</c> or <c>assistant-power</c>.</summary>
    public const string Header = "X-MasterHub-Client";

    public static AssistantLimits? FromHeader(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "assistant" => new AssistantLimits(false),
        "assistant-power" => new AssistantLimits(true),
        _ => null
    };
}

/// <summary>
/// The rules for what an assistant may set (conclusion of two design reviews of the product we compared with):
/// <list type="bullet">
/// <item>never an action that calls any service or runs anything the assistant names (unless "more power" is on);</item>
/// <item>risky targets – scripts, installers, shells – are never opened (unless "more power" is on);</item>
/// <item>anything that closes, quits, deletes or shuts down is accepted <b>only on a hold</b> (<c>keys.N:hold</c>), never on a plain press.</item>
/// </list>
/// A refusal says why and what would be accepted, so the model can retry correctly.
/// </summary>
public static class AssistantGuard
{
    /// <summary>Actions that call an arbitrary service the assistant names.</summary>
    // a URL call can reach any service, and a multi-action can hide any step: only with "more power" (T-17)
    private static readonly HashSet<DeckActionType> PowerOnly = new() { DeckActionType.HomeAssistantCallService, DeckActionType.HttpRequest, DeckActionType.MultiAction };

    /// <summary>Actions that close, quit, delete or shut down: hold only.</summary>
    private static readonly HashSet<DeckActionType> HoldOnly = new()
    {
        DeckActionType.SystemShutdown, DeckActionType.SystemRestart, DeckActionType.SystemSleep,
        DeckActionType.JetKvmPowerLong, DeckActionType.JetKvmReset,
        DeckActionType.CloseApplication, DeckActionType.SystemVirtualDesktopClose
    };

    /// <summary>Accepted from an assistant only on a hold.</summary>
    public static bool IsHoldOnly(DeckActionType action) => HoldOnly.Contains(action);

    /// <summary>Accepted from an assistant only with "more power".</summary>
    public static bool NeedsMorePower(DeckActionType action) => PowerOnly.Contains(action);

    private static readonly HashSet<string> RiskyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bat", ".cmd", ".ps1", ".psm1", ".psd1", ".ps1xml", ".vbs", ".vbe", ".js", ".jse", ".ws", ".wsf", ".wsh", ".wsc", ".sct", ".hta",
        ".py", ".pyw", ".pyz", ".pyzw", ".rb", ".pl", ".sh", ".ahk", ".au3", ".jar",
        ".msi", ".msp", ".mst", ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller", ".application", ".appref-ms", ".xbap",
        ".reg", ".inf", ".scr", ".com", ".pif", ".cpl", ".msc", ".chm", ".dll", ".lnk", ".url", ".website", ".settingcontent-ms"
    };

    private static readonly HashSet<string> RiskyPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "powershell_ise", "pwsh", "wt", "windowsterminal", "conhost", "openconsole", "bash", "sh", "wsl", "git-bash", "git-cmd",
        "wscript", "cscript", "mshta", "python", "python3", "pythonw", "py", "pyw", "node",
        "regedit", "regedt32", "rundll32", "regsvr32", "msiexec", "msbuild", "installutil", "mmc"
    };

    /// <summary>Shells from the Microsoft Store: in <c>shell:AppsFolder\…</c> they go by the name of their package.</summary>
    private static readonly string[] RiskyPackages = { "Microsoft.WindowsTerminal", "Microsoft.PowerShell", "PythonSoftwareFoundation.Python", "CanonicalGroupLimited.Ubuntu" };

    /// <summary>Shortcuts that close or delete things, as the keys that are really pressed (one key has several names: Del, Delete).</summary>
    private static readonly HashSet<string> DestructiveHotkeys = new[]
    {
        "Alt+F4", "Ctrl+W", "Ctrl+F4", "Ctrl+Q", "Delete", "Shift+Delete", "Ctrl+Shift+Delete", "Ctrl+Shift+W", "Alt+Shift+F4", "Ctrl+Alt+Delete"
    }.Select(h => PressedKeys(h)!).ToHashSet();

    public static void Check(ControlChange change, DeckActionType action, KeyGesture gesture, string at, AssistantLimits limits, ValidationResult result)
    {
        if (PowerOnly.Contains(action) && !limits.MorePower)
        {
            result.Errors.Add($"{at}: the action '{action}' is not allowed for an assistant (it can call any service). " +
                              "Use HomeAssistantToggle, HomeAssistantTurnOn or HomeAssistantTurnOff with an entity id instead, or ask the user to switch on \"more power\".");
        }

        if (action is DeckActionType.OpenApplication or DeckActionType.OpenFile && !limits.MorePower && IsRiskyTarget(change.Parameter))
        {
            result.Errors.Add($"{at}.parameter '{change.Parameter}' is a script, installer or shell: an assistant may not put it on a key. " +
                              "Choose a normal program or a document, or ask the user to switch on \"more power\".");
        }

        bool isHotkey = action is DeckActionType.Hotkey or DeckActionType.HotkeySwitch;
        bool destructive = HoldOnly.Contains(action) || (isHotkey && IsDestructiveHotkey(change.Parameter));
        if (destructive && gesture != KeyGesture.Hold)
        {
            string id = change.Control.Split(':')[0];
            result.Errors.Add($"{at}: '{action}'{(isHotkey ? $" ({change.Parameter})" : "")} closes or shuts something down, so it is only accepted on a hold. " +
                              $"Use the control id '{id}:hold' instead of '{change.Control}'.");
        }

        // a conditional or multi-state action carries other actions: each of them follows the same rules
        foreach (var (inner, parameter) in NestedActions.Of(action, change.Parameter))
        {
            Check(new ControlChange { Control = change.Control, Parameter = parameter }, inner, gesture, $"{at} (inside {action})", limits, result);
        }
    }

    public static bool IsRiskyTarget(string? target)
    {
        string t = (target ?? "").Trim().Trim('"').Trim();
        if (t.Length == 0) return false;
        if (StartsWith(t, "http://") || StartsWith(t, "https://")) return false;   // the browser shows it, as with OpenWebsite
        if (StartsWith(t, "ms-appinstaller:")) return true;

        // Windows opens the same file by more than one spelling
        var spellings = new List<string> { t, Environment.ExpandEnvironmentVariables(t) };
        if (StartsWith(t, "file:"))
        {
            string address = t.Split('?', '#')[0];
            spellings.Add(Uri.UnescapeDataString(t));
            spellings.Add(Uri.UnescapeDataString(address));
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.IsFile) spellings.Add(uri.LocalPath);
        }

        // The target may carry arguments ("cmd.exe /c del *") or have spaces inside a path: look at the whole text and at its first word.
        return spellings.Any(s => IsRiskyFile(s) || (FirstWord(s) is { } word && IsRiskyFile(word)));
    }

    /// <summary>The program of a command line; <c>null</c> when the first word is only the beginning of a path ("C:\My" of "C:\My files\a.pdf").</summary>
    private static string? FirstWord(string text)
    {
        string word = text.Split([' ', '\t', '"'], 2)[0];
        return word.IndexOfAny(['\\', '/']) < 0 || Path.HasExtension(word) ? word : null;
    }

    private static bool StartsWith(string text, string start) => text.StartsWith(start, StringComparison.OrdinalIgnoreCase);

    private static bool IsRiskyFile(string file)
    {
        file = file.TrimEnd('\\', '/', ' ', '\t', '.', '"');   // dots and spaces at the end do not count: "run.bat." runs run.bat
        string name = Path.GetFileName(file), extension = Path.GetExtension(name);
        if (RiskyExtensions.Contains(extension) || RiskyPackages.Any(p => StartsWith(name, p))) return true;

        if (extension.Length == 0 && file.Length > 2 && file[1] == ':')
        {
            if (RiskyExtensions.Any(e => File.Exists(file + e))) return true;   // "C:\tools\run" runs C:\tools\run.bat
            if (Directory.Exists(file)) return false;                           // a folder called "python"
        }
        return (extension.Length == 0 || extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))   // "Python.pdf" is a book
            && RiskyPrograms.Contains(Path.GetFileNameWithoutExtension(name));
    }

    /// <summary>Whether a shortcut, or either of the two of a switch (<c>Ctrl+M|Alt+F4</c>), closes or deletes something.</summary>
    public static bool IsDestructiveHotkey(string? hotkey)
    {
        if (string.IsNullOrWhiteSpace(hotkey)) return false;
        return hotkey.Split('|').Append(hotkey).Any(h => PressedKeys(h) is { } keys && DestructiveHotkeys.Contains(keys));
    }

    /// <summary>The shortcut read by the same parser that sends it, so every spelling it accepts is recognised here too.</summary>
    private static string? PressedKeys(string hotkey) =>
        SystemControl.HotkeyParser.Parse(hotkey) is { } combo ? string.Join('+', combo.Modifiers.Order().Append(combo.MainKey)) : null;
}
