using System.Text.Json;
using System.Text.Json.Serialization;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Workshop;

namespace Wrsr.ModManager.Cli;

/// <summary>What a command needs to do its work: the manager, the console and the global options.</summary>
internal sealed class CliContext
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Lazy<ModManagerService> _manager;

    public CliContext(Func<ModManagerService> manager, IAnsiConsole console, CancellationToken cancellationToken)
    {
        _manager = new Lazy<ModManagerService>(manager);
        Console = console;
        CancellationToken = cancellationToken;
    }

    public ModManagerService Manager => _manager.Value;

    public IAnsiConsole Console { get; }

    public CancellationToken CancellationToken { get; }

    /// <summary><c>--json</c>: print one JSON document instead of tables.</summary>
    public bool Json { get; set; }

    /// <summary><c>--dry-run</c>: report what would change without changing it.</summary>
    public bool DryRun { get; set; }

    /// <summary><c>--yes</c>: answer every confirmation with yes.</summary>
    public bool Yes { get; set; }

    /// <summary><c>--verbose</c>: show SteamCMD output and other detail.</summary>
    public bool Verbose { get; set; }

    /// <summary><c>--game</c>: use this folder for this run only.</summary>
    public string? GameOverride { get; set; }

    /// <summary>Prints a JSON document on standard output, bypassing markup and wrapping.</summary>
    public void WriteJson(object value)
    {
        Console.Profile.Out.Writer.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
        Console.Profile.Out.Writer.Flush();
    }

    /// <summary>Prints a line for people; suppressed in JSON mode so the output stays parseable.</summary>
    public void Info(string markup)
    {
        if (!Json)
        {
            Console.MarkupLine(markup);
        }
    }

    /// <summary>Prints plain text for people; suppressed in JSON mode.</summary>
    public void Plain(string text)
    {
        if (!Json)
        {
            Console.WriteLine(text);
        }
    }

    /// <summary>
    /// Makes sure a game copy is selected and scanned: the one given with <c>--game</c>, the saved
    /// one, or the first one found on this computer.
    /// </summary>
    /// <exception cref="NoGameException">No copy could be found.</exception>
    public GameInstall RequireGame()
    {
        var manager = Manager;
        if (!string.IsNullOrWhiteSpace(GameOverride))
        {
            return manager.UseGame(GameOverride, remember: false);
        }

        if (manager.Game is { } known)
        {
            manager.Refresh();
            return known;
        }

        var found = manager.EnsureGame();
        if (found is null)
        {
            throw new NoGameException();
        }

        Info($"[grey]Using the {Markup.Escape(Render.Platform(found.Platform))} copy in {Markup.Escape(found.RootPath)}.[/]");
        return found;
    }

    /// <summary>Asks a yes/no question. Without <c>--yes</c> on a non-interactive console the answer is an error.</summary>
    public bool Confirm(string question)
    {
        if (Yes || DryRun)
        {
            return true;
        }

        if (Json || !Console.Profile.Capabilities.Interactive)
        {
            throw new UsageException("This command asks for confirmation. Pass --yes to go ahead.");
        }

        return Console.Confirm(question, defaultValue: false);
    }

    /// <summary>
    /// Resolves what the user typed to an installed mod: an id, a Workshop URL, an exact title, or
    /// a part of a title that matches exactly one mod.
    /// </summary>
    /// <exception cref="ModManagerException">Nothing or more than one mod matches.</exception>
    public InstalledMod ResolveInstalled(string reference)
    {
        var mods = Manager.State.Mods;
        if (WorkshopCatalog.TryParseItemReference(reference, out var id))
        {
            return mods.FirstOrDefault(m => m.Id == id)
                   ?? throw new ModManagerException($"No installed mod has the id {id}. Run 'wrmm list' to see what is installed.");
        }

        var text = reference.Trim();
        var exact = mods.Where(m => string.Equals(m.Title, text, StringComparison.OrdinalIgnoreCase)).ToList();
        var candidates = exact.Count > 0 ? exact : mods.Where(m => m.Title.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();

        return candidates.Count switch
        {
            1 => candidates[0],
            0 => throw new ModManagerException($"No installed mod matches '{text}'. Run 'wrmm list' to see what is installed."),
            _ => throw new ModManagerException(
                $"'{text}' matches {candidates.Count} mods; use an id instead: "
                + string.Join(", ", candidates.Take(6).Select(m => $"{m.Id} ({m.Title})")) + (candidates.Count > 6 ? ", …" : ".")),
        };
    }

    /// <summary>A progress sink that prints SteamCMD output when <c>--verbose</c> is on and status lines otherwise.</summary>
    public IProgress<string> Log() => new LineProgress(line =>
    {
        if (Json)
        {
            return;
        }

        // SteamCMD is chatty; without --verbose only the manager's own messages (which end in "…" or ".") are shown.
        var own = line.EndsWith('…') || line.StartsWith("SteamCMD is ready", StringComparison.Ordinal);
        if (Verbose || own)
        {
            Console.MarkupLine("[grey]" + Markup.Escape(line) + "[/]");
        }
    });

    private sealed class LineProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}

/// <summary>The command line was valid syntax but cannot be carried out as written.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>No copy of the game is selected and none was found.</summary>
internal sealed class NoGameException() : Exception(
    "No copy of the game was found. Point the manager at it with 'wrmm game use <folder>' (the folder that contains SOVIET64.exe).");
