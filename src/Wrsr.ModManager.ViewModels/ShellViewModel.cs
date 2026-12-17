using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.ViewModels;

/// <summary>The pages of the app.</summary>
public enum AppPage
{
    /// <summary>Installed mods.</summary>
    Library,

    /// <summary>The Steam Workshop catalogue.</summary>
    Browse,

    /// <summary>Running and finished downloads.</summary>
    Downloads,

    /// <summary>Named sets of enabled mods.</summary>
    Profiles,

    /// <summary>Saved games and the mods they need.</summary>
    Saves,

    /// <summary>Problems found in the installation.</summary>
    Health,

    /// <summary>Built-in documentation.</summary>
    Help,

    /// <summary>Settings.</summary>
    Settings,
}

/// <summary>
/// The root view model: owns the session and every page, routes the title-bar search to the
/// page in view, and keeps the pages in step with the manager's state.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private bool _routingSearch;

    /// <summary>Creates the shell and its pages.</summary>
    public ShellViewModel(ModManagerService manager, IDispatcher dispatcher, IDialogService dialogs, IFilePicker picker, ILauncher launcher)
    {
        Session = new ManagerSession(manager, dispatcher, dialogs, picker, launcher);
        Downloads = new DownloadsViewModel(Session);
        Search = new SearchBoxViewModel(Session);
        Library = new LibraryViewModel(Session, Downloads);
        Browse = new BrowseViewModel(Session, Downloads);
        Profiles = new ProfilesViewModel(Session, Downloads);
        Saves = new SavesViewModel(Session, Downloads);
        Health = new HealthViewModel(Session);
        Settings = new SettingsViewModel(Session);
        FirstRun = new FirstRunViewModel(Session);

        Search.Submitted += OnSearchSubmitted;
        Search.TextEdited += OnSearchTextEdited;
        Library.PropertyChanged += (_, e) => MirrorQuery(e.PropertyName, AppPage.Library, Library);
        Browse.PropertyChanged += (_, e) => MirrorQuery(e.PropertyName, AppPage.Browse, Browse);
        Health.ShowInLibraryRequested += (_, query) => ShowInLibrary(query);
        FirstRun.Completed += OnFirstRunCompleted;
        Downloads.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DownloadsViewModel.ActiveCount))
            {
                ActiveDownloads = Downloads.ActiveCount;
            }
        };
        manager.StateChanged += OnStateChanged;
    }

    /// <summary>Shared services and status.</summary>
    public ManagerSession Session { get; }

    /// <summary>The title-bar search box.</summary>
    public SearchBoxViewModel Search { get; }

    /// <summary>The Library page.</summary>
    public LibraryViewModel Library { get; }

    /// <summary>The Browse Workshop page.</summary>
    public BrowseViewModel Browse { get; }

    /// <summary>The Downloads page.</summary>
    public DownloadsViewModel Downloads { get; }

    /// <summary>The Profiles page.</summary>
    public ProfilesViewModel Profiles { get; }

    /// <summary>The Saves page.</summary>
    public SavesViewModel Saves { get; }

    /// <summary>The Health page.</summary>
    public HealthViewModel Health { get; }

    /// <summary>The Settings page.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>The first-run page.</summary>
    public FirstRunViewModel FirstRun { get; }

    /// <summary>The page in view.</summary>
    [ObservableProperty]
    public partial AppPage CurrentPage { get; set; } = AppPage.Library;

    /// <summary>True until a game copy has been chosen; the app shows the first-run page instead of the pages.</summary>
    [ObservableProperty]
    public partial bool NeedsFirstRun { get; set; }

    /// <summary>"GOG · D:\Games\Soviet Republic", shown under the navigation.</summary>
    [ObservableProperty]
    public partial string GameSummary { get; set; } = "";

    /// <summary>Number of managed mods with a newer version; badge on Library.</summary>
    [ObservableProperty]
    public partial int UpdateCount { get; set; }

    /// <summary>Number of errors and warnings; badge on Health.</summary>
    [ObservableProperty]
    public partial int IssueCount { get; set; }

    /// <summary>Number of queued or running downloads; badge on Downloads.</summary>
    [ObservableProperty]
    public partial int ActiveDownloads { get; set; }

    /// <summary>True when the game can be started from here.</summary>
    [ObservableProperty]
    public partial bool CanLaunchGame { get; set; }

    /// <summary>
    /// Loads the saved game selection and scans it. Shows the first-run page when no game is
    /// known. Afterwards refreshes Workshop metadata in the background if the setting asks for it.
    /// </summary>
    public async Task InitializeAsync()
    {
        var manager = Session.Manager;

        // Only a copy the user chose earlier is used without asking: with several copies on one
        // computer, silently taking the first one found would manage the wrong game.
        if (manager.Game is null)
        {
            NeedsFirstRun = true;
            await FirstRun.DetectAsync().ConfigureAwait(true);
            return;
        }

        await Session.RunBackgroundAsync("Scanning mods…", manager.Refresh, LibraryState.Empty).ConfigureAwait(true);
        ReloadAll();
        if (manager.Settings.CheckUpdatesOnStart)
        {
            await CheckOnlineQuietlyAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Switches to a page and points the search box at it.</summary>
    [RelayCommand]
    public void Navigate(AppPage page)
    {
        CurrentPage = page;
    }

    /// <summary>Starts the game.</summary>
    [RelayCommand]
    public void LaunchGame()
    {
        if (Session.Manager.Game is not { } game)
        {
            return;
        }

        if (GameLauncher.TryLaunch(game, out var error))
        {
            Session.Notify(NotificationKind.Success, "Starting the game", $"{Session.Manager.EnabledMods().Count} managed mod(s) enabled.");
        }
        else
        {
            Session.Notify(NotificationKind.Error, "The game could not be started", error);
        }
    }

    /// <summary>Shows a query on the Library page.</summary>
    public void ShowInLibrary(string query)
    {
        CurrentPage = AppPage.Library;
        SetSearchText(query);
        _ = Library.SearchAsync(query);
    }

    /// <summary>Detaches from the manager.</summary>
    public void Dispose() => Session.Manager.StateChanged -= OnStateChanged;

    partial void OnCurrentPageChanged(AppPage value)
    {
        Search.Placeholder = value == AppPage.Browse ? "Search the Steam Workshop (Ctrl+K)" : "Search your mods (Ctrl+K)";
        SetSearchText(value == AppPage.Browse ? Browse.Query : Library.Query);

        if (value == AppPage.Browse && !Browse.HasLoaded && !Browse.IsLoading)
        {
            _ = Browse.SearchAsync();
        }
    }

    private void OnSearchSubmitted(object? sender, string text)
    {
        if (CurrentPage == AppPage.Browse)
        {
            _ = Browse.SearchAsync(text);
            return;
        }

        // From any other page a search means "find it among my mods".
        if (CurrentPage != AppPage.Library)
        {
            _routingSearch = true;
            CurrentPage = AppPage.Library;
            _routingSearch = false;
            SetSearchText(text);
        }

        _ = Library.SearchAsync(text);
    }

    private void OnSearchTextEdited(object? sender, string text)
    {
        // The library is local, so it can filter on every keystroke. The Workshop waits for Enter.
        if (!_routingSearch && CurrentPage == AppPage.Library)
        {
            _ = Library.SearchAsync(text);
        }
    }

    private void MirrorQuery(string? property, AppPage page, ModListViewModel list)
    {
        // Facets, sort and "did you mean" edit the query on the page; show the result in the box.
        if (property == nameof(ModListViewModel.Query) && CurrentPage == page && !string.Equals(Search.Text, list.Query, StringComparison.Ordinal))
        {
            SetSearchText(list.Query);
        }
    }

    private void SetSearchText(string text)
    {
        if (_routingSearch || string.Equals(Search.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        _routingSearch = true;
        try
        {
            Search.Text = text;
        }
        finally
        {
            _routingSearch = false;
        }
    }

    private void OnFirstRunCompleted(object? sender, EventArgs e)
    {
        NeedsFirstRun = false;
        ReloadAll();
        if (Session.Manager.Settings.CheckUpdatesOnStart)
        {
            _ = CheckOnlineQuietlyAsync();
        }
    }

    private void OnStateChanged(object? sender, EventArgs e) => Session.Dispatcher.Post(ReloadAll);

    private void ReloadAll()
    {
        var manager = Session.Manager;
        Library.Reload();
        Profiles.Reload();
        Saves.Reload();
        Health.Reload();
        Settings.Reload();
        Browse.RefreshInstalledState();
        Search.UpdateSuggestions();

        var game = manager.Game;
        GameSummary = game is null ? "No game selected" : $"{PlatformNames.Of(game.Platform)} · {game.RootPath}";
        CanLaunchGame = game is not null;
        UpdateCount = Library.UpdateCount;
        IssueCount = Health.AttentionCount;
    }

    private async Task CheckOnlineQuietlyAsync()
    {
        // Not through Session.RunAsync: a start-up check must not block the window or nag when offline.
        try
        {
            var manager = Session.Manager;
            await Task.Run(() => manager.RefreshMetadataAsync(TimeSpan.FromHours(6))).ConfigureAwait(true);
            var updates = manager.State.Documents.Count(d => d.Outdated && d.Origin == Core.ModOrigin.Managed);
            if (updates > 0)
            {
                Session.Notify(NotificationKind.Info, $"{updates} mod update(s) available", "Open the Library and choose “Update all”.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ModManagerException)
        {
            // Offline or Steam unavailable: the library still works from what is known locally.
        }
    }
}
