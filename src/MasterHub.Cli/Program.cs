using System.Text;
using MasterHub.Cli;
using MasterHub.Core.Diagnostics;

// A console program of its own: the app is a windowed program without a console, so a CLI cannot live inside it.
Console.OutputEncoding = Encoding.UTF8;
var runner = new CliRunner(localChecks: () => SystemChecks.Run(new SystemProbe()));
return await runner.RunAsync(args, Console.Out, Console.Error);
