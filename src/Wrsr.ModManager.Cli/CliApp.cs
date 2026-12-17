using System.CommandLine;
using Spectre.Console;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.Cli;

/// <summary>
/// The <c>wrmm</c> command-line application: parses the arguments, runs one command against the
/// shared <see cref="ModManagerService"/> and maps the outcome to an exit code.
/// </summary>
public static partial class CliApp
{
    /// <summary>Narrowest console the tables are laid out for.</summary>
    public const int MinimumWidth = 40;

    /// <summary>Width used when the output is not a terminal.</summary>
    public const int RedirectedWidth = 140;

    private static readonly Option<string?> GameOption = new("--game")
    {
        Description = "Use the game in this folder for this command only, instead of the saved one.",
        Recursive = true,
        HelpName = "folder",
    };

    private static readonly Option<bool> JsonOption = new("--json")
    {
        Description = "Print the result as JSON for scripts.",
        Recursive = true,
    };

    private static readonly Option<bool> DryRunOption = new("--dry-run")
    {
        Description = "Show what would change without changing anything.",
        Recursive = true,
    };

    private static readonly Option<bool> YesOption = new("--yes", "-y")
    {
        Description = "Do not ask for confirmation.",
        Recursive = true,
    };

    private static readonly Option<bool> NoColorOption = new("--no-color")
    {
        Description = "Plain text output without colours.",
        Recursive = true,
    };

    private static readonly Option<bool> VerboseOption = new("--verbose", "-v")
    {
        Description = "Show more detail, including SteamCMD's own output.",
        Recursive = true,
    };

    /// <summary>Runs one command line.</summary>
    /// <param name="args">The arguments after the program name.</param>
    /// <param name="manager">Creates the manager; called only when a command needs it.</param>
    /// <param name="console">Where results are written.</param>
    /// <param name="cancellationToken">Cancels a running command.</param>
    /// <param name="error">Where error messages go; standard error when omitted.</param>
    /// <returns>One of the <see cref="ExitCodes"/>.</returns>
    public static async Task<int> RunAsync(
        string[] args,
        Func<ModManagerService> manager,
        IAnsiConsole console,
        CancellationToken cancellationToken = default,
        TextWriter? error = null)
    {
        error ??= Console.Error;
        var context = new CliContext(manager, console, cancellationToken);
        var root = BuildRootCommand(context);
        var parse = root.Parse(args);

        context.Json = parse.GetValue(JsonOption);
        context.DryRun = parse.GetValue(DryRunOption);
        context.Yes = parse.GetValue(YesOption);
        context.Verbose = parse.GetValue(VerboseOption);
        context.GameOverride = parse.GetValue(GameOption);

        if (parse.GetValue(NoColorOption) || Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 })
        {
            console.Profile.Capabilities.ColorSystem = ColorSystem.NoColors;
            console.Profile.Capabilities.Ansi = false;
        }

        if (console.Profile.Width < MinimumWidth)
        {
            console.Profile.Width = RedirectedWidth;
        }

        if (parse.Errors.Count > 0)
        {
            foreach (var problem in parse.Errors)
            {
                error.WriteLine("error: " + problem.Message);
            }

            error.WriteLine("Run 'wrmm --help' to see the commands, or 'wrmm <command> --help' for one command.");
            return ExitCodes.Usage;
        }

        try
        {
            var configuration = new InvocationConfiguration
            {
                Output = console.Profile.Out.Writer,
                Error = error,
                EnableDefaultExceptionHandler = false,
            };
            return await parse.InvokeAsync(configuration, cancellationToken).ConfigureAwait(false);
        }
        catch (UsageException ex)
        {
            error.WriteLine("error: " + ex.Message);
            return ExitCodes.Usage;
        }
        catch (NoGameException ex)
        {
            error.WriteLine("error: " + ex.Message);
            return ExitCodes.NoGame;
        }
        catch (ModManagerException ex)
        {
            error.WriteLine("error: " + ex.Message);
            return ExitCodes.Failed;
        }
        catch (OperationCanceledException)
        {
            error.WriteLine("Cancelled.");
            return ExitCodes.Cancelled;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error.WriteLine("error: " + ex.Message);
            return ExitCodes.Failed;
        }
    }

    /// <summary>Builds the complete command tree. Exposed so the reference documentation can be generated from it.</summary>
    internal static RootCommand BuildRootCommand(CliContext context)
    {
        var root = new RootCommand(
            "wrmm manages mods for Workers & Resources: Soviet Republic on Steam, GOG, Epic and standalone copies.\n"
            + "It browses and downloads Steam Workshop items, switches mods on and off, keeps profiles, and checks saves.");

        root.Options.Add(GameOption);
        root.Options.Add(JsonOption);
        root.Options.Add(DryRunOption);
        root.Options.Add(YesOption);
        root.Options.Add(NoColorOption);
        root.Options.Add(VerboseOption);

        root.Subcommands.Add(GameCommand(context));
        root.Subcommands.Add(ListCommand(context));
        root.Subcommands.Add(SearchCommand(context));
        root.Subcommands.Add(InfoCommand(context));
        root.Subcommands.Add(InstallCommand(context));
        root.Subcommands.Add(UpdateCommand(context));
        root.Subcommands.Add(EnableCommand(context, enable: true));
        root.Subcommands.Add(EnableCommand(context, enable: false));
        root.Subcommands.Add(RemoveCommand(context));
        root.Subcommands.Add(AdoptCommand(context));
        root.Subcommands.Add(ConvertCommand(context));
        root.Subcommands.Add(ProfileCommand(context));
        root.Subcommands.Add(SaveCommand(context));
        root.Subcommands.Add(PackCommand(context));
        root.Subcommands.Add(DoctorCommand(context));
        root.Subcommands.Add(ConfigCommand(context));
        root.Subcommands.Add(SteamCmdCommand(context));
        root.Subcommands.Add(DocsCommand(context));
        return root;
    }

    /// <summary>Wraps a synchronous command body.</summary>
    private static void Run(this Command command, Func<ParseResult, int> body) =>
        command.SetAction((parse, _) => Task.FromResult(body(parse)));

    /// <summary>Wraps an asynchronous command body.</summary>
    private static void Run(this Command command, Func<ParseResult, Task<int>> body) =>
        command.SetAction((parse, _) => body(parse));

    /// <summary>The exit code for a batch in which some items may have failed.</summary>
    private static int BatchExitCode(int succeeded, int failed) =>
        failed == 0 ? ExitCodes.Success : succeeded == 0 ? ExitCodes.Failed : ExitCodes.Partial;
}
