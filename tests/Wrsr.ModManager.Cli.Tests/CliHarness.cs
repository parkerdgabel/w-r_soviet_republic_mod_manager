using System.Text.Json;
using Spectre.Console;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Cli.Tests;

/// <summary>The result of one <c>wrmm</c> invocation.</summary>
public sealed record CliResult(int ExitCode, string Output, string Error)
{
    /// <summary>The output parsed as JSON (for commands run with <c>--json</c>).</summary>
    public JsonElement Json => JsonDocument.Parse(Output).RootElement;
}

/// <summary>Runs the real command-line application against a throw-away machine and a fake Steam.</summary>
public sealed class CliHarness : IDisposable
{
    public CliHarness(bool withGame = true)
    {
        if (withGame)
        {
            GameFolder = Machine.AddStandaloneGame();
            Machine.RegisterGog(GameFolder);
        }

        Steam.Add(100, "Tram Depot", "Building", "Depot").Requires = [200];
        Steam.Add(200, "Shared Textures", "Building");
        Steam.Add(300, "Tatra T3 Tram", "Vehicle", "Tram").ItemType = "WORKSHOP_ITEMTYPE_VEHICLE";
        Steam.Add(310, "Tatra KT4 Tram", "Vehicle", "Tram").ItemType = "WORKSHOP_ITEMTYPE_VEHICLE";
        Steam.Add(400, "Members Only Bus", "Vehicle", "Bus").AccessDenied = true;
    }

    public GameFixture Machine { get; } = new();

    public FakeSteam Steam => Machine.Steam;

    public string GameFolder { get; } = "";

    public string Wip(ulong id) => Path.Combine(GameFolder, "media_soviet", "workshop_wip", id.ToString());

    public async Task<CliResult> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(output),

            // Without this, Spectre.Console notices a CI system (GITHUB_ACTIONS and the like) and
            // switches colour codes back on, so the same test would see different text there.
            Enrichment = new ProfileEnrichment { UseDefaultEnrichers = false },
        });
        console.Profile.Width = 220;

        // A new manager per invocation, like a new process: state must come from disk.
        var exit = await CliApp.RunAsync(args, Machine.CreateManager, console, TestContext.Current.CancellationToken, error);
        return new CliResult(exit, output.ToString(), error.ToString());
    }

    public void Dispose() => Machine.Dispose();
}
