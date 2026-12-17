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
        _window = new MainWindow();
        _window.Activate();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // Keep the window alive and tell the user where the details are: losing a half-finished
        // download to an unexpected error in a view is worse than showing a message.
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath, $"{DateTimeOffset.Now:u} {e.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done about a log that cannot be written.
        }

        e.Handled = true;
        _window?.ReportUnexpectedError(e.Exception);
    }
}
