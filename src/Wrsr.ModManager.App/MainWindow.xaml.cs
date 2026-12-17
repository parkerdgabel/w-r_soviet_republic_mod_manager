using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Wrsr.ModManager.Desktop.Services;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop;

/// <summary>The application window. All content lives in <see cref="ShellView"/>.</summary>
public sealed partial class MainWindow : Window
{
    private readonly ShellViewModel _viewModel;
    private readonly ShellView _shell;

    /// <summary>Creates the window, the manager and the view models, and starts loading.</summary>
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;

        var manager = ModManagerService.CreateDefault();
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _viewModel = new ShellViewModel(
            manager,
            new UiDispatcher(DispatcherQueue),
            new DialogService(() => Content?.XamlRoot, () => _shell?.ActualTheme ?? ElementTheme.Default),
            new FilePicker(handle),
            new Launcher());

        _shell = new ShellView(_viewModel);
        Content = _shell;
        SetTitleBar(_shell.TitleBarElement);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 900));

        ApplyTheme(manager.Settings.Theme);
        _viewModel.Settings.ThemeChanged += (_, theme) => ApplyTheme(theme);
        Closed += (_, _) => _viewModel.Dispose();

        _ = _viewModel.InitializeAsync();
    }

    /// <summary>Shows an unexpected error as a notification.</summary>
    public void ReportUnexpectedError(Exception exception) =>
        _viewModel.Session.Notify(NotificationKind.Error, "Something went wrong", $"{exception.Message} Details were written to {App.CrashLogPath}.");

    private void ApplyTheme(string theme)
    {
        _shell.RequestedTheme = theme switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        // The caption buttons are drawn by the system and need to be told separately.
        AppWindow.TitleBar.PreferredTheme = theme switch
        {
            "light" => TitleBarTheme.Light,
            "dark" => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }
}
