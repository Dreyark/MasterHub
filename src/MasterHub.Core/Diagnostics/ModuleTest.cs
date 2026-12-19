using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MasterHub.Core.Models;

namespace MasterHub.Core.Diagnostics;

/// <summary>The colour a test step shows.</summary>
public enum TestColour
{
    Red = 0,
    Green = 1,
    Blue = 2,
    White = 3,
    Off = 4
}

/// <summary>One step of the module test: a colour on one screen or light (<c>Index</c> -1 = all of the module).</summary>
public readonly record struct TestStep(int Index, TestColour Colour)
{
    public (byte R, byte G, byte B) Rgb => Colour switch
    {
        TestColour.Red => (255, 0, 0),
        TestColour.Green => (0, 255, 0),
        TestColour.Blue => (0, 0, 255),
        TestColour.White => (255, 255, 255),
        _ => (0, 0, 0)
    };
}

/// <summary>
/// The module test (T-29): all screens or lights red, green, blue, white, off, then each one alone in white. Only colour
/// commands of the documented protocol are used and nothing is stored in the module.
/// </summary>
public static class ModuleTest
{
    public static readonly TimeSpan AllStep = TimeSpan.FromMilliseconds(800);
    public static readonly TimeSpan SingleStep = TimeSpan.FromMilliseconds(400);

    /// <summary>How many screens or lights of a module can be shown one by one (0 = only all at once).</summary>
    public static int SingleCount(MasterHubModuleType module) => module switch
    {
        MasterHubModuleType.KeyDeck15 => 15,
        MasterHubModuleType.Fader5 => 5,
        MasterHubModuleType.Knob3 => 3,
        _ => 0
    };

    /// <summary>The roller module has no lights, so there is nothing to show on it.</summary>
    public static bool HasSomethingToShow(MasterHubModuleType module) => module is
        MasterHubModuleType.BaseStation or MasterHubModuleType.KeyDeck15 or MasterHubModuleType.Fader5 or
        MasterHubModuleType.Knob3 or MasterHubModuleType.DialDisplay;

    public static IReadOnlyList<TestStep> Plan(MasterHubModuleType module)
    {
        var steps = new List<TestStep>();
        if (!HasSomethingToShow(module)) return steps;

        foreach (var colour in new[] { TestColour.Red, TestColour.Green, TestColour.Blue, TestColour.White, TestColour.Off })
            steps.Add(new TestStep(-1, colour));

        for (int i = 0; i < SingleCount(module); i++)
        {
            steps.Add(new TestStep(i, TestColour.White));
            steps.Add(new TestStep(i, TestColour.Off));
        }

        return steps;
    }

    /// <summary>
    /// Runs the test on one module. The module is held while it runs and is always given back, also when it is cancelled.
    /// </summary>
    /// <returns><c>false</c> when the module could not be taken or went away (unplugged, standby).</returns>
    public static async Task<bool> RunAsync(IDiagnosticsHardware hardware, MasterHubModuleType module,
        Action<TestStep, int, int>? onStep = null, CancellationToken ct = default, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        delay ??= static (time, token) => Task.Delay(time, token);

        var steps = Plan(module);
        if (steps.Count == 0) return false;

        try
        {
            for (int i = 0; i < steps.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (!hardware.HoldModule(module)) return false;

                var step = steps[i];
                var (r, g, b) = step.Rgb;
                if (step.Index < 0 || step.Colour != TestColour.Off) onStep?.Invoke(step, i + 1, steps.Count);
                if (hardware.ShowTestColour(module, step.Index, r, g, b) != 0) return false;

                await delay(step.Index < 0 ? AllStep : SingleStep, ct).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            hardware.ReleaseModule(module);
        }
    }
}
