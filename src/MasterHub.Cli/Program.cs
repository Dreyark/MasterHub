using System.Text;
using MasterHub.Cli;
using MasterHub.Core.Diagnostics;
using MasterHub.Core.SystemControl;

// A console program of its own: the app is a windowed program without a console, so a CLI cannot live inside it.
Console.OutputEncoding = Encoding.UTF8;
if (args.Length > 0 && TestCopy.IsAskedFor(args[..1]))
{
    TestCopy.TurnOn();   // everything below now reads the data folder of the test copy
    args = args[1..];
}
// the checks of this PC look for the real deck, which the test copy leaves alone
var runner = new CliRunner(localChecks: TestCopy.IsOn ? null : () => SystemChecks.Run(new SystemProbe()));
return await runner.RunAsync(args, Console.Out, Console.Error);
