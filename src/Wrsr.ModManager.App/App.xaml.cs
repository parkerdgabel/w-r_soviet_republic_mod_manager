using Microsoft.UI.Xaml;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.Desktop;

/// <summary>The application: creates the one window and records crashes.</summary>
public partial class App : Application
{
    private MainWindow? _window;

    /// <summary>Creates the application.</summary>
    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    /// <summary>The file unexpected errors are appended to.</summary>
    public static string CrashLogPath => Path.Combine(AppPaths.Default().Root, "crash.log");

    /// <inheritdoc />
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception ex)
        {
            // Without a window nothing can be shown, so at least leave the reason where a bug
            // report can pick it up, then let the failure take its course.
            WriteCrashLog(ex);
            throw;
        }
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // Keep the window alive and tell the user where the details are: losing a half-finished
        // download to an unexpected error in a view is worse than showing a message.
        WriteCrashLog(e.Exception, e.Message);

        // Before the window exists there is nowhere to show a message and nothing to keep alive.
        if (_window is null)
        {
            return;
        }

        e.Handled = true;
        _window.ReportUnexpectedError(e.Exception);
    }

    private static void WriteCrashLog(Exception exception, string? message = null)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);

            // XAML errors carry their useful text (which resource, which line) in the event's
            // message, not in the exception, so both are written.
            var note = string.IsNullOrWhiteSpace(message) || message == exception.Message ? "" : message + Environment.NewLine;
            File.AppendAllText(CrashLogPath, $"{DateTimeOffset.Now:u} {note}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done about a log that cannot be written.
        }
    }
}
