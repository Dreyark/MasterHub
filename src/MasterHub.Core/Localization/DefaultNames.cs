using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace MasterHub.Core.Localization;

/// <summary>
/// The names the app gives to what it creates: pages, folders, profiles, the back key. They are taken in the language of the app
/// when the thing is created and saved with it; an existing name is never translated afterwards.
/// </summary>
public static class DefaultNames
{
    /// <summary>"Page 2" (numbers from 1).</summary>
    public static string Page(int number) => string.Format(Text("Default_PageName", "Page {0}"), number);

    public static string Folder => Text("Default_FolderName", "New folder");

    /// <summary>The profile the app starts with.</summary>
    public static string FirstProfile => Text("Default_FirstProfile", "Default");

    public static string NewProfile => Text("Default_NewProfile", "New profile");

    /// <summary>A profile from a vendor package whose file name says nothing.</summary>
    public static string ImportedProfile => Text("Default_ImportedProfile", "MasterHUB profile");

    public static string Macro => Text("Macro_DefaultName", "New macro");

    /// <summary>A fader that controls nothing.</summary>
    public static string NoTarget => Text("Slider_Unassigned", "⚪ None (Unassigned)");

    public static string BackTitle => Text("Deck_Back", "BACK");

    public static string BackSubtitle => Text("Sub_GoBack", "Go Back");

    /// <summary>
    /// The name of a page that got another number. Only a name the app gave itself changes ("Page 3", also in a language that is not
    /// the active one), and it stays in its own language; a name the user typed is returned as it is.
    /// </summary>
    public static string Renumbered(string name, int number)
    {
        var template = LocalizationService.Instance.InEveryLanguage("Default_PageName").FirstOrDefault(t => IsNumbered(name, t));
        return template == null ? name : string.Format(template, number);
    }

    private static bool IsNumbered(string name, string template)
    {
        int hole = template.IndexOf("{0}", StringComparison.Ordinal);
        return hole >= 0 && !string.IsNullOrEmpty(name) &&
               Regex.IsMatch(name, "^" + Regex.Escape(template[..hole]) + "[0-9]+" + Regex.Escape(template[(hole + 3)..]) + "$");
    }

    private static string Text(string key, string fallback) => LocalizationService.Instance.GetString(key, fallback);
}
