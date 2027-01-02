using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MasterHub.Core.SystemControl;

/// <summary>
/// The test copy: a second MasterHub that somebody starts by hand to try things out, next to the one in use. It has its own data folder and a
/// virtual deck. While it is on, the USB transport (and the Razer and Wooting services) finds nothing, so nothing in this process can
/// reach a real module, whatever asks for it.
/// </summary>
public static class TestCopy
{
    /// <summary>Starts the test copy. Has to be given to the app itself; the CLI takes the same word to talk to it.</summary>
    public const string Argument = "--test-copy";

    public static bool IsOn { get; private set; }

    /// <summary>Port of the plugin host: the app in use keeps its own.</summary>
    public static int PluginPort => IsOn ? 28223 : 28123;

    /// <summary>First port of the local API.</summary>
    public static int ApiPort => IsOn ? 28950 : 28900;

    public static bool IsAskedFor(IEnumerable<string>? args) =>
        args?.Any(a => a.Equals(Argument, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>
    /// The first thing the process does, or not at all: there is no way back, and it throws when somebody has already been given the folder of
    /// the app in use.
    /// </summary>
    public static void TurnOn()
    {
        if (IsOn) return;
        if (AppFolder.IsInUse) throw new InvalidOperationException("The test copy must be turned on before anything asks for the data folder.");
        IsOn = true;
    }
}

/// <summary>The one place that knows where MasterHub keeps its profiles, settings and media.</summary>
public static class AppFolder
{
    private static volatile bool s_inUse;

    internal static bool IsInUse => s_inUse;

    /// <summary><c>%APPDATA%\MasterHub</c>, or the folder of the test copy.</summary>
    public static string Path
    {
        get
        {
            s_inUse = true;
            return For(TestCopy.IsOn);
        }
    }

    public static string At(params string[] parts) => System.IO.Path.Combine(parts.Prepend(Path).ToArray());

    /// <summary>The folder of the app in use or of the test copy, whichever process asks.</summary>
    public static string For(bool testCopy) => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), testCopy ? "MasterHub Test" : "MasterHub");
}
