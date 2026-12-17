using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;
using Wrsr.ModManager.Services.Discovery;
using Wrsr.ModManager.Services.Library;
using Wrsr.ModManager.Services.Settings;
using Wrsr.ModManager.Services.Workshop;

namespace Wrsr.ModManager.Services;

/// <summary>
/// The application's single entry point: everything the command line and the desktop app can do
/// goes through this class, so both behave the same.
/// </summary>
/// <remarks>
/// The manager keeps a <see cref="State"/> snapshot of the selected game copy. Operations that
/// change files refresh it and raise <see cref="StateChanged"/>. Errors that the user can act on
/// are thrown as <see cref="ModManagerException"/> with a message that can be shown as it is.
/// </remarks>
public sealed class ModManagerService
{
    /// <summary>Number of results on one page of Workshop search results.</summary>
    public const int WorkshopPageSize = 30;

    private readonly SettingsStore _settingsStore;
    private readonly GameLocator _locator;
    private readonly Lock _gate = new();
    private LibraryState _state = LibraryState.Empty;
    private GameInstall? _game;
    private ManagedLibrary? _library;

    /// <summary>Creates a manager over the given data folder.</summary>
    /// <param name="paths">Where the manager keeps its own files.</param>
    /// <param name="http">Client used for all Steam requests.</param>
    /// <param name="locator">Finds installed copies of the game.</param>
    public ModManagerService(AppPaths paths, HttpClient http, GameLocator locator)
        : this(paths, locator, new SteamCmdClient(paths.SteamCmd, http), http)
    {
    }

    internal ModManagerService(AppPaths paths, GameLocator locator, SteamCmdClient steamCmd, HttpClient http)
    {
        Paths = paths;
        _locator = locator;
        _settingsStore = new SettingsStore(paths);
        Settings = _settingsStore.Load();
        Profiles = new ProfileStore(paths.Profiles);
        Packs = new LoosePackInstaller(paths.Packs);
        Catalog = new WorkshopCatalog(http, paths.Cache, () => SettingsStore.GetSteamApiKey(Settings));
        SteamCmd = steamCmd;

        if (!string.IsNullOrWhiteSpace(Settings.GamePath))
        {
            _game = _locator.FromPath(Settings.GamePath, Settings.Platform);
        }
    }

    /// <summary>Creates a manager with the default data folder, registry and network client.</summary>
    public static ModManagerService CreateDefault()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("wrsr-mod-manager/0.1");
        return new ModManagerService(AppPaths.Default(), http, new GameLocator());
    }

    /// <summary>Raised after <see cref="State"/> has been replaced.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Where the manager keeps its own files.</summary>
    public AppPaths Paths { get; }

    /// <summary>User settings. Call <see cref="SaveSettings"/> after changing them.</summary>
    public AppSettings Settings { get; }

    /// <summary>Saved profiles.</summary>
    public ProfileStore Profiles { get; }

    /// <summary>Loose-file packs.</summary>
    public LoosePackInstaller Packs { get; }

    /// <summary>The Workshop catalogue and its cache.</summary>
    public WorkshopCatalog Catalog { get; }

    /// <summary>The SteamCMD downloader.</summary>
    public SteamCmdClient SteamCmd { get; }

    /// <summary>The selected game copy, or null when none has been chosen or it has gone away.</summary>
    public GameInstall? Game => _game;

    /// <summary>The folder that holds the mods the manager owns.</summary>
    public ManagedLibrary Library
    {
        get
        {
            var path = string.IsNullOrWhiteSpace(Settings.LibraryPath) ? Paths.DefaultLibrary : Settings.LibraryPath;
            if (_library is null || !string.Equals(_library.RootPath, Path.GetFullPath(path), StringComparison.Ordinal))
            {
                _library = new ManagedLibrary(path);
            }

            return _library;
        }
    }

    /// <summary>The result of the last <see cref="Refresh"/>.</summary>
    public LibraryState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>Writes <see cref="Settings"/> to disk.</summary>
    public void SaveSettings() => _settingsStore.Save(Settings);

    // ------------------------------------------------------------------ game selection

    /// <summary>Looks for installed copies of the game on every supported store.</summary>
    public IReadOnlyList<GameInstall> DetectGames() => _locator.FindAll();

    /// <summary>
    /// Selects the game copy in <paramref name="path"/> and remembers it. The platform is taken from
    /// <paramref name="platform"/>, or else from detection, or else assumed to be standalone.
    /// </summary>
    /// <param name="path">The game folder, or any path inside it.</param>
    /// <param name="platform">The store the copy came from; null to detect it.</param>
    /// <param name="remember">Save the choice in the settings. False selects the copy for this run only.</param>
    /// <exception cref="ModManagerException">The folder does not contain the game.</exception>
    public GameInstall UseGame(string path, StorePlatform? platform = null, bool remember = true)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ModManagerException("No game folder was given.");
        }

        var full = Path.GetFullPath(path);
        var candidate = _locator.FromPath(full, platform ?? StorePlatform.Standalone)
            ?? throw new ModManagerException($"'{full}' does not look like a copy of the game: it has no {GameIds.MediaFolderName} folder.");

        // A folder a store knows about keeps that store's identity unless the caller insists otherwise.
        var detected = platform is null ? DetectGames().FirstOrDefault(g => SamePath(g.RootPath, candidate.RootPath)) : null;
        var game = detected ?? candidate;

        _game = game;
        if (remember)
        {
            Settings.GamePath = game.RootPath;
            Settings.Platform = game.Platform;
            SaveSettings();
        }

        Refresh();
        return game;
    }

    /// <summary>
    /// Selects the first detected copy when none is selected yet. Returns the selected copy, or
    /// null when the game could not be found.
    /// </summary>
    public GameInstall? EnsureGame()
    {
        if (_game is not null)
        {
            return _game;
        }

        var found = DetectGames().FirstOrDefault();
        return found is null ? null : UseGame(found.RootPath, found.Platform);
    }

    // ------------------------------------------------------------------ state

    /// <summary>Rescans the disk and rebuilds <see cref="State"/>. Uses cached Workshop metadata only.</summary>
    public LibraryState Refresh()
    {
        var state = BuildState();
        lock (_gate)
        {
            _state = state;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
        return state;
    }

    /// <summary>
    /// Fetches Workshop metadata (titles, authors, update times and, optionally, requirements) for
    /// the installed mods, then refreshes. Network failures leave the cached metadata in place.
    /// </summary>
    /// <param name="maxAge">Cached metadata newer than this is not fetched again.</param>
    /// <param name="includeRequirements">Also read each item's required items (one request per item, cached afterwards).</param>
    /// <param name="cancellationToken">Cancels the requests.</param>
    /// <returns>True when Steam could be reached.</returns>
    public async Task<bool> RefreshMetadataAsync(TimeSpan maxAge, bool includeRequirements = false, CancellationToken cancellationToken = default)
    {
        var ids = WorkshopCandidates(State.Mods).ToList();
        var online = true;

        try
        {
            var items = await Catalog.GetItemsAsync(ids, maxAge, cancellationToken).ConfigureAwait(false);
            if (includeRequirements)
            {
                foreach (var item in items)
                {
                    await Catalog.GetWithRequirementsAsync(item.Id, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (IsNetworkFailure(ex, cancellationToken))
        {
            online = false;
        }

        Refresh();
        return online;
    }

    private LibraryState BuildState()
    {
        var game = _game;
        if (game is null)
        {
            return LibraryState.Empty;
        }

        var snapshot = LibraryScanner.Scan(game, Library);
        var mods = snapshot.Mods.ToList();
        mods.AddRange(Packs.List().Select(pack => LoosePackInstaller.Describe(pack, game)));

        var workshop = WorkshopCandidates(mods)
            .Select(Catalog.TryGetCached)
            .Where(item => item is not null)
            .Select(item => item!)
            .ToArray();

        var saves = SaveReader.ReadAll(game);
        var modArray = mods.ToArray();
        var outdated = Analysis.Outdated(workshop, snapshot.InstalledVersions).ToHashSet();
        var gaps = Analysis.DependencyGaps(modArray, workshop).Select(g => g.ModId).ToHashSet();
        var byId = workshop.ToDictionary(w => w.Id);

        var documents = modArray
            .Select(m => byId.TryGetValue(m.Id, out var w)
                ? SearchDocModule.OfBoth(m, w, outdated.Contains(m.Id), gaps.Contains(m.Id))
                : SearchDocModule.OfInstalled(m))
            // "Updated" means the version of the mod, not the moment its files were copied here.
            .Select(d => d.Origin != ModOrigin.LoosePack && snapshot.InstalledVersions.TryGetValue(d.Id, out var version)
                ? SearchDocModule.WithUpdated(d, version)
                : d)
            .ToList();

        var issues = Analysis.Run(new AnalysisInput(game.RootPath, modArray, workshop, snapshot.InstalledVersions, saves.ToArray()));
        var steamUser = _locator.FindSteamInstallation()?.LocalUserId ?? 0;

        return new LibraryState(game, modArray, snapshot.Deployed, snapshot.InstalledVersions, saves, issues, documents, new SearchIndex(documents), steamUser);
    }

    // ------------------------------------------------------------------ enabling and profiles

    /// <summary>Ids of the managed mods that are currently enabled.</summary>
    public IReadOnlyList<ulong> EnabledMods() =>
        State.Mods.Where(m => m.Origin == ModOrigin.Managed && m.Enabled).Select(m => m.Id).Order().ToList();

    /// <summary>Works out what has to change so that exactly <paramref name="desired"/> managed mods are enabled.</summary>
    public DeployPlan PlanEnabled(IEnumerable<ulong> desired)
    {
        var state = State;
        return Deployment.Plan(
            Library.Ids(),
            state.Deployed,
            desired,
            Settings.DeployMode,
            state.Mods.Where(m => m.Origin == ModOrigin.SteamSubscribed).Select(m => m.Id));
    }

    /// <summary>Enables or disables managed mods, leaving every other mod as it is.</summary>
    /// <param name="ids">The mods to change.</param>
    /// <param name="enabled">True to enable, false to disable.</param>
    /// <param name="dryRun">Report what would happen without changing anything.</param>
    public IReadOnlyList<DeployOutcome> SetEnabled(IEnumerable<ulong> ids, bool enabled, bool dryRun = false)
    {
        var desired = EnabledMods().ToHashSet();
        var requested = ids.Distinct().ToList();
        var refused = new List<DeployOutcome>();

        foreach (var id in requested)
        {
            var mod = State.Mods.FirstOrDefault(m => m.Id == id && m.Origin != ModOrigin.Managed);
            var managed = Library.Contains(id);

            if (!managed && mod is not null)
            {
                refused.Add(new DeployOutcome(DeployOp.NewBlocked(id, CannotToggleReason(mod)), false, CannotToggleReason(mod)));
            }
            else if (enabled)
            {
                desired.Add(id);
            }
            else
            {
                desired.Remove(id);
            }
        }

        var outcomes = ApplyDesired(desired, dryRun)
            .Where(o => requested.Contains(ModIdOf(o.Operation)))
            .Concat(refused)
            .ToList();
        return outcomes;
    }

    /// <summary>
    /// True when a profile is the one last saved or switched to <em>and</em> the enabled managed
    /// mods still are exactly its mods (those of them that are in the library). Flipping a single
    /// switch afterwards makes no profile active, so the marker never claims more than is true.
    /// </summary>
    public bool IsActiveProfile(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!string.Equals(profile.Name, Settings.ActiveProfile, StringComparison.Ordinal))
        {
            return false;
        }

        var wanted = profile.EnabledMods.Where(Library.Contains).ToHashSet();
        return wanted.SetEquals(EnabledMods());
    }

    /// <summary>Enables exactly the mods of a profile and disables every other managed mod.</summary>
    /// <exception cref="ModManagerException">The profile does not exist.</exception>
    public IReadOnlyList<DeployOutcome> ApplyProfile(string name, bool dryRun = false)
    {
        var profile = Profiles.Find(name) ?? throw new ModManagerException($"There is no profile named '{name}'.");
        var outcomes = ApplyDesired(profile.EnabledMods, dryRun);

        if (!dryRun)
        {
            Settings.ActiveProfile = profile.Name;
            SaveSettings();
        }

        return outcomes;
    }

    /// <summary>Saves the currently enabled managed mods as a profile, replacing one with the same name.</summary>
    public Profile SaveCurrentAsProfile(string name, string description = "")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ModManagerException("A profile needs a name.");
        }

        var now = DateTimeOffset.UtcNow;
        var existing = Profiles.Find(name.Trim());
        var profile = ProfileModule.WithMods(existing ?? ProfileModule.Create(name.Trim(), description, now), EnabledMods(), now);

        Profiles.Save(profile);
        return profile;
    }

    private IReadOnlyList<DeployOutcome> ApplyDesired(IEnumerable<ulong> desired, bool dryRun)
    {
        var game = RequireGame();
        var plan = PlanEnabled(desired);
        var outcomes = new DeploymentExecutor(game, Library).Apply(plan, DeployOptions(), dryRun);

        if (!dryRun && plan.Operations.Length > 0)
        {
            Refresh();
        }

        return outcomes;
    }

    private DeployOptions DeployOptions() => new(Settings.OwnerIdPolicy, State.LocalSteamUser, Settings.CustomOwnerId);

    private static string CannotToggleReason(InstalledMod mod) => mod.Origin switch
    {
        ModOrigin.SteamSubscribed => "Steam loads its own subscriptions. Unsubscribe in Steam to disable it, or convert it to a managed mod.",
        ModOrigin.LocalWip => "This folder was not created by the manager. Adopt it into the library to switch it on and off.",
        ModOrigin.LoosePack => "Loose-file packs are installed or uninstalled as a whole.",
        _ => "The mod is not in the library.",
    };

    private static ulong ModIdOf(DeployOp operation) => operation switch
    {
        DeployOp.Deploy d => d.ModId,
        DeployOp.Undeploy u => u.ModId,
        DeployOp.Redeploy r => r.ModId,
        DeployOp.Blocked b => b.ModId,
        _ => 0,
    };

    // ------------------------------------------------------------------ search

    /// <summary>Searches the installed mods.</summary>
    /// <param name="raw">The query as typed (see the search syntax in the user guide).</param>
    /// <param name="offset">Index of the first result to return.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    public SearchResults SearchLibrary(string raw, int offset = 0, int limit = 50) =>
        State.Index.Search(raw ?? "", DateTimeOffset.UtcNow, offset, limit);

    /// <summary>
    /// Searches the Steam Workshop. Steam matches the words, the category and tags and applies the
    /// sort order; the remaining filters are applied to the returned page. When Steam cannot be
    /// reached, the items seen in earlier sessions are searched instead.
    /// </summary>
    /// <param name="raw">The query as typed.</param>
    /// <param name="page">Page number, starting at 1.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<WorkshopSearchResults> SearchWorkshopAsync(string raw, int page = 1, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        var query = Query.Parse(raw ?? "", DateTimeOffset.UtcNow);

        try
        {
            var fetched = await Catalog.BrowseAsync(QueryTranslator.Translate(query, page, WorkshopPageSize), cancellationToken).ConfigureAwait(false);
            var results = new SearchIndex(MergeWithInstalled(fetched.Items)).FilterInOrder(query);
            var notice = results.Total < fetched.Items.Count
                ? $"{fetched.Items.Count - results.Total} of the {fetched.Items.Count} items on this page are hidden by filters that Steam cannot apply."
                : "";
            return new WorkshopSearchResults(results, fetched.Page, fetched.PageCount, fetched.Total, false, notice);
        }
        catch (Exception ex) when (IsNetworkFailure(ex, cancellationToken))
        {
            var cached = new SearchIndex(MergeWithInstalled(Catalog.CachedItems));
            var results = cached.Search(query, (page - 1) * WorkshopPageSize, WorkshopPageSize);
            var pages = (int)Math.Ceiling(results.Total / (double)WorkshopPageSize);
            return new WorkshopSearchResults(
                results, page, pages, results.Total, true,
                $"Steam could not be reached ({ex.Message}). Showing the {cached.Count} items seen in earlier sessions.");
        }
    }

    /// <summary>
    /// Searches installed mods and every Workshop item the manager has seen, ranked together.
    /// The first page of matching Workshop results is fetched beforehand when Steam is reachable.
    /// </summary>
    /// <param name="raw">The query as typed.</param>
    /// <param name="offset">Index of the first result to return.</param>
    /// <param name="limit">Maximum number of results to return.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<WorkshopSearchResults> SearchEverythingAsync(string raw, int offset = 0, int limit = 50, CancellationToken cancellationToken = default)
    {
        var query = Query.Parse(raw ?? "", DateTimeOffset.UtcNow);
        var offline = false;
        var notice = "";
        var total = 0;

        try
        {
            total = (await Catalog.BrowseAsync(QueryTranslator.Translate(query, 1, WorkshopPageSize), cancellationToken).ConfigureAwait(false)).Total;
        }
        catch (Exception ex) when (IsNetworkFailure(ex, cancellationToken))
        {
            offline = true;
            notice = $"Steam could not be reached ({ex.Message}). Workshop results come from earlier sessions.";
        }

        var installed = State.Documents.Select(d => d.Id).ToHashSet();
        var documents = State.Documents
            .Concat(Catalog.CachedItems.Where(i => !installed.Contains(i.Id)).Select(SearchDocModule.OfWorkshop))
            .ToList();
        var results = new SearchIndex(documents).Search(query, offset, limit);
        var pages = (int)Math.Ceiling(results.Total / (double)Math.Max(1, limit));
        return new WorkshopSearchResults(results, (offset / Math.Max(1, limit)) + 1, pages, total, offline, notice);
    }

    /// <summary>Suggests completions for a partly typed query, drawing on the installed mods and the search history.</summary>
    public IReadOnlyList<Suggestion> Suggest(string input, int limit = 8) =>
        Core.Search.Suggest.Complete(State.Index, input ?? "", Settings.SearchHistory, limit);

    /// <summary>Adds a query to the search history and saves it.</summary>
    public void RememberSearch(string raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            Settings.RememberSearch(raw.Trim());
            SaveSettings();
        }
    }

    private List<SearchDoc> MergeWithInstalled(IEnumerable<WorkshopItem> items)
    {
        var state = State;
        var installed = new Dictionary<ulong, SearchDoc>();
        foreach (var doc in state.Documents)
        {
            installed.TryAdd(doc.Id, doc);
        }

        var mods = state.Mods.GroupBy(m => m.Id).ToDictionary(g => g.Key, g => g.First());
        return items
            .Select(item => installed.TryGetValue(item.Id, out var doc) && mods.TryGetValue(item.Id, out var mod)
                ? SearchDocModule.OfBoth(mod, item, doc.Outdated || IsNewer(item, state), doc.MissingDependencies)
                : SearchDocModule.OfWorkshop(item))
            .ToList();
    }

    private static bool IsNewer(WorkshopItem item, LibraryState state) =>
        state.InstalledVersions.TryGetValue(item.Id, out var installed) && item.UpdatedUtc > installed.AddSeconds(1);

    // ------------------------------------------------------------------ installing

    /// <summary>
    /// Downloads Workshop items into the library. Collections are expanded, and required items are
    /// added unless <paramref name="includeRequirements"/> is false.
    /// </summary>
    /// <param name="ids">Workshop item or collection ids.</param>
    /// <param name="enable">Enable the items once they are in the library.</param>
    /// <param name="includeRequirements">Also install what the items require.</param>
    /// <param name="force">Download again even when the library copy is current.</param>
    /// <param name="log">Receives progress messages and SteamCMD's output.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ModManagerException">Steam could not be reached or SteamCMD could not be set up.</exception>
    public async Task<IReadOnlyList<InstallResult>> InstallAsync(
        IEnumerable<ulong> ids,
        bool enable = true,
        bool includeRequirements = true,
        bool force = false,
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        var requested = ids.Where(i => i != 0).Distinct().ToList();
        var results = new List<InstallResult>();
        if (requested.Count == 0)
        {
            return results;
        }

        IReadOnlyList<WorkshopItem> items;
        var unknown = new List<ulong>();
        HashSet<ulong> roots;

        try
        {
            log?.Report("Looking up the items on the Workshop…");
            var expanded = await Catalog.ExpandCollectionsAsync(requested, cancellationToken).ConfigureAwait(false);
            roots = expanded.ToHashSet();

            if (includeRequirements)
            {
                items = await Catalog.ResolveWithRequirementsAsync(expanded, unknown, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                items = await Catalog.GetItemsAsync(expanded, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
                unknown.AddRange(expanded.Except(items.Select(i => i.Id)));
            }
        }
        catch (Exception ex) when (IsNetworkFailure(ex, cancellationToken))
        {
            throw new ModManagerException($"The Steam Workshop could not be reached: {ex.Message}", ex);
        }

        results.AddRange(unknown.Select(id => new InstallResult(
            id, id.ToString(), InstallStatus.NotFound, "There is no visible Workshop item with this id.", roots.Contains(id))));

        var subscribed = State.Mods.Where(m => m.Origin == ModOrigin.SteamSubscribed).Select(m => m.Id).ToHashSet();
        var download = new List<WorkshopItem>();
        var ready = new List<ulong>();

        foreach (var item in items)
        {
            var isRoot = roots.Contains(item.Id);
            if (subscribed.Contains(item.Id))
            {
                results.Add(new InstallResult(item.Id, item.Title, InstallStatus.ManagedBySteam, "Already installed as a Steam subscription.", isRoot));
            }
            else if (!force && Library.Contains(item.Id) && IsCurrent(Library.ReadMetadata(item.Id), item))
            {
                results.Add(new InstallResult(item.Id, item.Title, InstallStatus.UpToDate, "Already in the library and up to date.", isRoot));
                ready.Add(item.Id);
            }
            else
            {
                download.Add(item);
            }
        }

        if (download.Count > 0)
        {
            IReadOnlyList<SteamCmdItemResult> downloaded;
            try
            {
                await SteamCmd.EnsureInstalledAsync(log, cancellationToken).ConfigureAwait(false);
                log?.Report($"Downloading {download.Count} item(s) with SteamCMD…");
                downloaded = await SteamCmd.DownloadAsync(download.Select(i => i.Id).ToList(), Settings.SteamCmdUser, log, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WorkshopException or HttpRequestException or IOException or System.ComponentModel.Win32Exception)
            {
                throw new ModManagerException($"SteamCMD could not be run: {ex.Message}", ex);
            }

            var updatedDeployed = new List<ulong>();
            foreach (var result in downloaded)
            {
                var item = download.First(i => i.Id == result.Id);
                var isRoot = roots.Contains(item.Id);
                if (!result.Success)
                {
                    results.Add(new InstallResult(item.Id, item.Title, InstallStatus.Failed, DownloadFailureMessage(result.Error), isRoot));
                    continue;
                }

                try
                {
                    var existed = Library.Contains(item.Id);
                    Library.Import(result.Path, "workshop", item.Id, item.UpdatedUtc, move: true);
                    results.Add(new InstallResult(
                        item.Id, item.Title, existed ? InstallStatus.Updated : InstallStatus.Installed,
                        existed ? "Updated to the latest version." : "Added to the library.", isRoot));
                    ready.Add(item.Id);

                    if (existed && State.Deployed.Any(d => d.ModId == item.Id && d.Kind != DeployedKind.Foreign))
                    {
                        updatedDeployed.Add(item.Id);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    results.Add(new InstallResult(item.Id, item.Title, InstallStatus.Failed, $"Downloaded, but it could not be moved into the library: {ex.Message}", isRoot));
                }
            }

            Redeploy(updatedDeployed);
        }

        if (enable && ready.Count > 0 && _game is not null)
        {
            SetEnabled(ready, true);
        }
        else
        {
            Refresh();
        }

        return results;
    }

    /// <summary>
    /// Adds a mod from a folder or a <c>.zip</c> archive on disk to the library.
    /// </summary>
    /// <param name="path">A mod folder (containing <c>workshopconfig.ini</c>) or a <c>.zip</c> of one.</param>
    /// <param name="enable">Enable the mod afterwards.</param>
    /// <returns>The id the mod was stored under.</returns>
    /// <exception cref="ModManagerException">The path does not exist or is not a folder or <c>.zip</c>.</exception>
    public ulong ImportLocal(string path, bool enable = true)
    {
        ulong id;
        try
        {
            if (Directory.Exists(path))
            {
                id = Library.Import(ManagedLibrary.FindModRoot(path), "import");
            }
            else if (File.Exists(path) && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                id = Library.ImportZip(path);
            }
            else
            {
                throw new ModManagerException($"'{path}' is neither a folder nor a .zip archive.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new ModManagerException($"'{path}' could not be imported: {ex.Message}", ex);
        }

        if (enable && _game is not null)
        {
            SetEnabled([id], true);
        }
        else
        {
            Refresh();
        }

        return id;
    }

    /// <summary>Compares the installed mods with the Workshop and lists those with a newer version.</summary>
    /// <exception cref="ModManagerException">Steam could not be reached.</exception>
    public async Task<IReadOnlyList<UpdateInfo>> CheckUpdatesAsync(CancellationToken cancellationToken = default)
    {
        var state = State;
        WorkshopItem[] items;
        try
        {
            items = [.. await Catalog.GetItemsAsync(WorkshopCandidates(state.Mods), TimeSpan.Zero, cancellationToken).ConfigureAwait(false)];
        }
        catch (Exception ex) when (IsNetworkFailure(ex, cancellationToken))
        {
            throw new ModManagerException($"The Steam Workshop could not be reached: {ex.Message}", ex);
        }

        var byId = items.ToDictionary(i => i.Id);
        var updates = Analysis.Outdated(items, state.InstalledVersions)
            .Select(id =>
            {
                var mod = state.Mods.First(m => m.Id == id);
                return new UpdateInfo(id, byId[id].Title, mod.Origin, state.InstalledVersions[id], byId[id].UpdatedUtc);
            })
            .OrderBy(u => u.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        Refresh();
        return updates;
    }

    /// <summary>
    /// Downloads newer versions of managed mods. Steam subscriptions are reported but left to Steam.
    /// </summary>
    /// <param name="ids">The mods to update, or null for every outdated mod.</param>
    /// <param name="log">Receives progress messages.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    public async Task<IReadOnlyList<InstallResult>> UpdateAsync(IEnumerable<ulong>? ids = null, IProgress<string>? log = null, CancellationToken cancellationToken = default)
    {
        var updates = await CheckUpdatesAsync(cancellationToken).ConfigureAwait(false);
        var wanted = ids?.ToHashSet();
        var selected = updates.Where(u => wanted is null || wanted.Contains(u.Id)).ToList();
        var results = new List<InstallResult>();

        results.AddRange(selected
            .Where(u => u.Origin != ModOrigin.Managed)
            .Select(u => new InstallResult(
                u.Id, u.Title, InstallStatus.ManagedBySteam,
                u.Origin == ModOrigin.SteamSubscribed
                    ? "Steam updates its subscriptions the next time it runs."
                    : "Not managed: adopt the folder into the library to update it here.",
                true)));

        var managed = selected.Where(u => u.Origin == ModOrigin.Managed).Select(u => u.Id).ToList();
        if (managed.Count > 0)
        {
            results.AddRange(await InstallAsync(managed, enable: false, includeRequirements: false, force: true, log, cancellationToken).ConfigureAwait(false));
        }

        if (wanted is not null)
        {
            results.AddRange(wanted
                .Where(id => selected.All(u => u.Id != id))
                .Select(id => new InstallResult(id, TitleOf(id), InstallStatus.UpToDate, "No newer version is available.", true)));
        }

        return results;
    }

    // ------------------------------------------------------------------ adopting, converting, removing

    /// <summary>
    /// Moves a folder that someone else placed in <c>workshop_wip</c> into the library and enables
    /// it again, so it can be switched on and off like any managed mod.
    /// </summary>
    /// <param name="folderName">Name of the folder inside <c>workshop_wip</c>.</param>
    /// <returns>The id the mod was stored under.</returns>
    /// <exception cref="ModManagerException">The folder does not exist or already belongs to the manager.</exception>
    public ulong Adopt(string folderName)
    {
        var game = RequireGame();
        var folder = FileOps.ResolveInside(game.WorkshopWipPath, folderName);
        if (!Directory.Exists(folder))
        {
            throw new ModManagerException($"There is no folder '{folderName}' in workshop_wip.");
        }

        if (ulong.TryParse(folderName, out var existing) && State.Deployed.Any(d => d.ModId == existing && d.Kind != DeployedKind.Foreign))
        {
            throw new ModManagerException($"'{folderName}' is already managed.");
        }

        ulong id;
        try
        {
            id = Library.Import(folder, "adopted", move: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ModManagerException($"'{folderName}' could not be moved into the library: {ex.Message}", ex);
        }

        Refresh();
        SetEnabled([id], true);
        return id;
    }

    /// <summary>
    /// Copies a Steam subscription into the library. The copy can only be enabled after
    /// unsubscribing in Steam, because the game would otherwise load the item twice.
    /// </summary>
    /// <exception cref="ModManagerException">The item is not a Steam subscription.</exception>
    public ulong ConvertSubscription(ulong id)
    {
        var state = State;
        var mod = state.Mods.FirstOrDefault(m => m.Id == id && m.Origin == ModOrigin.SteamSubscribed)
            ?? throw new ModManagerException($"{id} is not a Steam subscription.");

        try
        {
            Library.Import(mod.Path, "workshop", id, state.InstalledVersions.TryGetValue(id, out var version) ? version : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ModManagerException($"'{mod.Title}' could not be copied into the library: {ex.Message}", ex);
        }

        Refresh();
        return id;
    }

    /// <summary>
    /// Removes a managed mod (disabling it first) or uninstalls a loose-file pack.
    /// </summary>
    /// <exception cref="ModManagerException">The mod belongs to Steam or to nobody the manager knows.</exception>
    public void Remove(ulong id)
    {
        var state = State;
        var pack = state.Mods.FirstOrDefault(m => m.Id == id && m.Origin == ModOrigin.LoosePack);
        if (pack is not null)
        {
            Packs.Uninstall(pack.Title, RequireGame());
            Refresh();
            return;
        }

        if (!Library.Contains(id))
        {
            var other = state.Mods.FirstOrDefault(m => m.Id == id);
            throw new ModManagerException(other is null
                ? $"There is no mod with the id {id}."
                : other.Origin == ModOrigin.SteamSubscribed
                    ? "Steam owns this mod: unsubscribe from it in Steam to remove it."
                    : "This folder was not created by the manager. Adopt it first, or delete the folder yourself.");
        }

        if (_game is not null && state.Deployed.Any(d => d.ModId == id && d.Kind != DeployedKind.Foreign))
        {
            var failed = SetEnabled([id], false).FirstOrDefault(o => !o.Success);
            if (failed is not null)
            {
                throw new ModManagerException($"The mod could not be disabled, so it was not removed: {failed.Message}");
            }
        }

        try
        {
            Library.Remove(id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ModManagerException($"The mod could not be deleted: {ex.Message}", ex);
        }

        Refresh();
    }

    /// <summary>Installs a loose-file pack: a folder or <c>.zip</c> whose files overlay the game's <c>media_soviet</c> folder.</summary>
    /// <param name="source">Folder or <c>.zip</c> archive.</param>
    /// <param name="name">Name to list the pack under; defaults to the file or folder name.</param>
    /// <param name="dryRun">Report what would be written without changing anything.</param>
    public LoosePack InstallPack(string source, string? name = null, bool dryRun = false)
    {
        var game = RequireGame();
        var packName = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(source.TrimEnd('/', '\\')) : name.Trim();

        try
        {
            var pack = Packs.Install(source, packName, game, dryRun);
            if (!dryRun)
            {
                Refresh();
            }

            return pack;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            throw new ModManagerException($"The pack could not be installed: {ex.Message}", ex);
        }
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The title of a mod or Workshop item, or its id when nothing is known about it.</summary>
    public string TitleOf(ulong id) =>
        State.Mods.FirstOrDefault(m => m.Id == id)?.Title
        ?? Catalog.TryGetCached(id)?.Title
        ?? id.ToString();

    /// <summary>True for ids from the range the manager hands out to mods that have no Workshop id.</summary>
    public static bool IsLocalId(ulong id) => id == 0 || id >= ManagedLibrary.FirstLocalId;

    private void Redeploy(IReadOnlyCollection<ulong> ids)
    {
        if (ids.Count == 0 || _game is null)
        {
            return;
        }

        // The files in the library were replaced: copies are stale and owner ids need re-applying.
        var operations = ids.Select(id => DeployOp.NewRedeploy(id, Settings.DeployMode)).ToArray();
        new DeploymentExecutor(_game, Library).Apply(new DeployPlan(operations, []), DeployOptions());
    }

    private GameInstall RequireGame() =>
        _game ?? throw new ModManagerException("No game folder is selected. Run 'wrmm game detect' or choose the folder in Settings.");

    private static IEnumerable<ulong> WorkshopCandidates(IEnumerable<InstalledMod> mods) =>
        mods.Where(m => m.Origin != ModOrigin.LoosePack && !IsLocalId(m.Id)).Select(m => m.Id).Distinct();

    private static bool IsCurrent(ModMetadata metadata, WorkshopItem item) =>
        metadata.WorkshopUpdatedUtc is { } installed && item.UpdatedUtc <= installed.AddSeconds(1);

    private static string DownloadFailureMessage(string error) =>
        error.Contains("Access Denied", StringComparison.OrdinalIgnoreCase) || error.Contains("No subscription", StringComparison.OrdinalIgnoreCase)
            ? $"{error} Steam does not offer this item to anonymous users. Sign in once with 'wrmm steamcmd login <account>' using an account that owns the game."
            : string.IsNullOrWhiteSpace(error) ? "SteamCMD did not report the item as downloaded." : error;

    private static bool IsNetworkFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is WorkshopException or HttpRequestException or IOException
        || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static bool SamePath(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
