namespace Wrsr.ModManager.Cli;

/// <summary>Process exit codes of <c>wrmm</c>. Scripts can rely on these values.</summary>
public static class ExitCodes
{
    /// <summary>The command did what was asked.</summary>
    public const int Success = 0;

    /// <summary>The command failed; the reason was printed.</summary>
    public const int Failed = 1;

    /// <summary>The command line could not be understood, or a confirmation was needed and not given.</summary>
    public const int Usage = 2;

    /// <summary>No copy of the game is selected and none could be found.</summary>
    public const int NoGame = 3;

    /// <summary>Some of the requested items succeeded and some failed.</summary>
    public const int Partial = 4;

    /// <summary><c>doctor</c> found errors, or <c>save inspect</c> found missing mods.</summary>
    public const int ProblemsFound = 5;

    /// <summary><c>update --check</c> found newer versions.</summary>
    public const int UpdatesAvailable = 6;

    /// <summary>The command was cancelled.</summary>
    public const int Cancelled = 130;

    /// <summary>Every code with its meaning, for the help text and the documentation.</summary>
    public static IReadOnlyList<(int Code, string Meaning)> All { get; } =
    [
        (Success, "Success."),
        (Failed, "The command failed; the reason is printed on the error stream."),
        (Usage, "The command line was not understood, or a confirmation was required (pass --yes)."),
        (NoGame, "No game folder is selected and none was found."),
        (Partial, "Some items succeeded and some failed."),
        (ProblemsFound, "doctor found errors, or save inspect found missing mods."),
        (UpdatesAvailable, "update --check found newer versions."),
        (Cancelled, "Cancelled with Ctrl+C."),
    ];
}
