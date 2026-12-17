using Spectre.Console;
using Wrsr.ModManager.Cli;
using Wrsr.ModManager.Services;

// The entry point only wires the real console and data folder to the application; everything
// else lives in CliApp so that tests can drive it with a fake machine.
Console.OutputEncoding = System.Text.Encoding.UTF8;
using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};

// When the output is piped or the terminal does not report a usable width, lay tables out for a
// fixed width instead of squeezing them into nothing.
var console = AnsiConsole.Console;
if (Console.IsOutputRedirected || console.Profile.Width < CliApp.MinimumWidth)
{
    console.Profile.Width = int.TryParse(Environment.GetEnvironmentVariable("COLUMNS"), out var columns) && columns >= CliApp.MinimumWidth
        ? columns
        : CliApp.RedirectedWidth;
}

return await CliApp.RunAsync(args, ModManagerService.CreateDefault, console, cancel.Token);
