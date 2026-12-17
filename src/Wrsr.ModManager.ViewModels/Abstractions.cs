namespace Wrsr.ModManager.ViewModels;

/// <summary>Runs work on the user-interface thread. Background progress reports go through this.</summary>
public interface IDispatcher
{
    /// <summary>Queues <paramref name="action"/> to run on the user-interface thread.</summary>
    void Post(Action action);
}

/// <summary>A dispatcher that runs everything at once on the calling thread; for tests and console hosts.</summary>
public sealed class ImmediateDispatcher : IDispatcher
{
    /// <inheritdoc />
    public void Post(Action action) => action();
}

/// <summary>Asks the user questions in dialogs.</summary>
public interface IDialogService
{
    /// <summary>Asks a yes/no question. Returns true when the user confirms.</summary>
    /// <param name="title">Dialog title.</param>
    /// <param name="message">What is about to happen.</param>
    /// <param name="confirmText">Label of the confirming button, e.g. "Remove".</param>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>Asks for one line of text. Returns null when the user cancels.</summary>
    /// <param name="title">Dialog title.</param>
    /// <param name="label">What the text is for.</param>
    /// <param name="initial">Text to start with.</param>
    Task<string?> PromptAsync(string title, string label, string initial = "");
}

/// <summary>Lets the user choose files and folders.</summary>
public interface IFilePicker
{
    /// <summary>Asks for a folder. Returns null when the user cancels.</summary>
    Task<string?> PickFolderAsync();

    /// <summary>Asks for an existing file with one of the extensions (such as ".zip"). Returns null when the user cancels.</summary>
    Task<string?> PickFileAsync(params string[] extensions);

    /// <summary>Asks where to save a file. Returns null when the user cancels.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName, string extension);
}

/// <summary>Opens things outside the application.</summary>
public interface ILauncher
{
    /// <summary>Opens a web page in the default browser.</summary>
    void OpenUrl(string url);

    /// <summary>Shows a folder in the file manager.</summary>
    void OpenFolder(string path);

    /// <summary>
    /// Starts a program in its own visible console window. Used for SteamCMD's interactive
    /// sign-in, where the user types their password into SteamCMD itself.
    /// </summary>
    /// <returns>False when the program could not be started.</returns>
    bool RunInConsole(System.Diagnostics.ProcessStartInfo start);
}

/// <summary>How prominent a notification is.</summary>
public enum NotificationKind
{
    /// <summary>Neutral information.</summary>
    Info,

    /// <summary>Something worked.</summary>
    Success,

    /// <summary>Something needs attention.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Error,
}

/// <summary>A message shown at the top of the window until dismissed.</summary>
/// <param name="Kind">How prominent it is.</param>
/// <param name="Title">Short headline.</param>
/// <param name="Message">Details.</param>
public sealed record Notification(NotificationKind Kind, string Title, string Message);

/// <summary>A piece of text that is either plain or a search match to emphasise.</summary>
/// <param name="Text">The characters.</param>
/// <param name="IsMatch">True when the piece matched the search and should be highlighted.</param>
public sealed record TextSegment(string Text, bool IsMatch)
{
    /// <summary>Splits <paramref name="text"/> into plain and matching pieces for the given search terms.</summary>
    public static IReadOnlyList<TextSegment> Split(string text, string[] terms)
    {
        text ??= "";
        var spans = Core.Search.Highlight.Spans(terms ?? [], text);
        if (spans.Length == 0)
        {
            return text.Length == 0 ? [] : [new TextSegment(text, false)];
        }

        var segments = new List<TextSegment>();
        var position = 0;
        foreach (var span in spans)
        {
            if (span.Start > position)
            {
                segments.Add(new TextSegment(text[position..span.Start], false));
            }

            segments.Add(new TextSegment(text.Substring(span.Start, span.Length), true));
            position = span.Start + span.Length;
        }

        if (position < text.Length)
        {
            segments.Add(new TextSegment(text[position..], false));
        }

        return segments;
    }
}
