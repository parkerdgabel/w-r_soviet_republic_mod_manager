using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.ViewModels;

/// <summary>
/// What the Library and Browse pages have in common: a query, the matching mods, filter
/// check boxes with counts, a sort order, the selected mod's details and the actions on a mod.
/// </summary>
public abstract partial class ModListViewModel : ObservableObject
{
    private bool _settingSort;

    /// <summary>Creates the list.</summary>
    protected ModListViewModel(ManagerSession session, DownloadsViewModel downloads, IReadOnlyList<SortOption> sortOptions)
    {
        Session = session;
        Downloads = downloads;
        SortOptions = sortOptions;
        SelectedSort = sortOptions[0];
        Details = new ModDetailsViewModel(session, downloads);
    }

    /// <summary>Shared services.</summary>
    protected ManagerSession Session { get; }

    /// <summary>The download queue.</summary>
    protected DownloadsViewModel Downloads { get; }

    /// <summary>The mods on the current page of results.</summary>
    public ObservableCollection<ModItemViewModel> Items { get; } = [];

    /// <summary>Filter groups with counts for the current results.</summary>
    public ObservableCollection<FacetGroupViewModel> Facets { get; } = [];

    /// <summary>Problems with the query text, phrased for the user.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>The sort orders on offer.</summary>
    public IReadOnlyList<SortOption> SortOptions { get; }

    /// <summary>Details of the selected mod.</summary>
    public ModDetailsViewModel Details { get; }

    /// <summary>The query in the search syntax. Facets and the sort menu edit this text.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = "";

    /// <summary>One line describing the results, e.g. "42 mods".</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>"Showing results for …" when typos were corrected; otherwise empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCorrection))]
    public partial string CorrectedQuery { get; set; } = "";

    /// <summary>What to show instead of an empty list.</summary>
    [ObservableProperty]
    public partial string EmptyMessage { get; set; } = "";

    /// <summary>True when there are no results to show.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>True while results are being fetched.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>The selected row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ModItemViewModel? SelectedItem { get; set; }

    /// <summary>The chosen sort order.</summary>
    [ObservableProperty]
    public partial SortOption SelectedSort { get; set; }

    /// <summary>True when the spelling was corrected to find results.</summary>
    public bool HasCorrection => CorrectedQuery.Length > 0;

    /// <summary>True when a mod is selected and the details pane has something to show.</summary>
    public bool HasSelection => SelectedItem is not null;

    /// <summary>Runs the current query again.</summary>
    public abstract Task SearchAsync();

    /// <summary>Replaces the query and searches.</summary>
    public Task SearchAsync(string query)
    {
        Query = query ?? "";
        return SearchAsync();
    }

    partial void OnSelectedItemChanged(ModItemViewModel? value) => _ = Details.LoadAsync(value);

    partial void OnSelectedSortChanged(SortOption value)
    {
        if (!_settingSort && value is not null)
        {
            Query = Core.Search.Query.SetSort(Query, value.Key);
            SearchSoon();
        }
    }

    /// <summary>Removes every filter and word from the query.</summary>
    [RelayCommand]
    public Task ClearFiltersAsync() => SearchAsync("");

    /// <summary>Switches a managed mod on or off. Bound to the row's switch.</summary>
    [RelayCommand]
    public async Task SetEnabledAsync(ModItemViewModel? item)
    {
        if (item is null || !item.CanToggle)
        {
            return;
        }

        var enable = item.IsEnabled;
        var outcomes = await Session.RunBackgroundAsync(
            enable ? $"Enabling {item.Title}…" : $"Disabling {item.Title}…",
            () => Session.Manager.SetEnabled([item.Id], enable),
            []).ConfigureAwait(true);

        var failure = outcomes.FirstOrDefault(o => !o.Success);
        if (failure is not null)
        {
            Session.Notify(NotificationKind.Error, $"{item.Title} could not be {(enable ? "enabled" : "disabled")}", failure.Message);
        }
    }

    /// <summary>Downloads a Workshop item (with what it requires) and enables it.</summary>
    [RelayCommand]
    public void Install(ModItemViewModel? item)
    {
        if (item is not null)
        {
            Downloads.Enqueue([item.Id], item.Title);
        }
    }

    /// <summary>Downloads the newer version of a mod.</summary>
    [RelayCommand]
    public void Update(ModItemViewModel? item)
    {
        if (item is not null)
        {
            Downloads.EnqueueUpdate([item.Id], item.Title);
        }
    }

    /// <summary>Deletes a managed mod or loose pack after confirmation.</summary>
    [RelayCommand]
    public async Task RemoveAsync(ModItemViewModel? item)
    {
        if (item is null || !item.CanRemove)
        {
            return;
        }

        var saves = Session.Manager.State.Saves.Where(s => s.RequiredMods.Contains(item.Id)).Select(s => s.Name).ToList();
        var warning = saves.Count > 0 ? $"\n\n{saves.Count} saved game(s) use it: {string.Join(", ", saves.Take(4))}{(saves.Count > 4 ? "…" : "")}." : "";
        if (!await Session.Dialogs.ConfirmAsync("Remove this mod?", $"“{item.Title}” will be disabled and deleted from the library.{warning}", "Remove").ConfigureAwait(true))
        {
            return;
        }

        if (await Session.RunBackgroundAsync($"Removing {item.Title}…", () => Session.Manager.Remove(item.Id)).ConfigureAwait(true))
        {
            Session.Notify(NotificationKind.Success, $"Removed {item.Title}");
        }
    }

    /// <summary>Takes over a hand-copied folder so it can be managed.</summary>
    [RelayCommand]
    public async Task AdoptAsync(ModItemViewModel? item)
    {
        if (item is null || !item.CanAdopt)
        {
            return;
        }

        var mod = Session.Manager.State.Mods.FirstOrDefault(m => m.Id == item.Id && m.Origin == ModOrigin.LocalWip);
        if (mod is null)
        {
            return;
        }

        var id = await Session.RunBackgroundAsync($"Adopting {item.Title}…", () => Session.Manager.Adopt(Path.GetFileName(mod.Path)), 0UL).ConfigureAwait(true);
        if (id != 0)
        {
            Session.Notify(NotificationKind.Success, $"{item.Title} is now managed", "It can be switched on and off, updated and added to profiles.");
        }
    }

    /// <summary>Copies a Steam subscription into the library.</summary>
    [RelayCommand]
    public async Task ConvertAsync(ModItemViewModel? item)
    {
        if (item is null || !item.CanConvert)
        {
            return;
        }

        var id = await Session.RunBackgroundAsync($"Copying {item.Title}…", () => Session.Manager.ConvertSubscription(item.Id), 0UL).ConfigureAwait(true);
        if (id != 0)
        {
            Session.Notify(NotificationKind.Info, $"{item.Title} was copied into the library", "Unsubscribe from it in Steam, then enable the copy here.");
        }
    }

    /// <summary>Opens the mod's Workshop page in the browser.</summary>
    [RelayCommand]
    public void OpenWorkshopPage(ModItemViewModel? item)
    {
        if (item is { WorkshopUrl.Length: > 0 })
        {
            Session.Launcher.OpenUrl(item.WorkshopUrl);
        }
    }

    /// <summary>Shows search results in the list, the facets and the summary.</summary>
    protected void Show(SearchResults results, string noun)
    {
        var selected = SelectedItem?.Id;

        Items.Clear();
        foreach (var hit in results.Hits)
        {
            Items.Add(new ModItemViewModel(hit.Doc, results.HighlightTerms));
        }

        Facets.Clear();
        foreach (var facet in results.Facets.Where(f => f.Values.Length > 0))
        {
            Facets.Add(new FacetGroupViewModel(facet.Field, facet.Title, facet.Values.Select(v => new FacetValueViewModel(facet.Field, v, OnFacetToggled)).ToList()));
        }

        Warnings.Clear();
        foreach (var warning in results.Query.Warnings)
        {
            Warnings.Add(warning);
        }

        CorrectedQuery = results.CorrectedQuery;
        IsEmpty = results.Hits.Length == 0;
        Summary = results.Total == 1 ? $"1 {noun}" : $"{results.Total:N0} {noun}s";

        _settingSort = true;
        SelectedSort = SortOptions.FirstOrDefault(o => o.Key == results.Query.Sort) ?? SortOptions[0];
        _settingSort = false;

        // Keep the selection across refreshes so the details pane does not jump away.
        SelectedItem = selected is null ? null : Items.FirstOrDefault(i => i.Id == selected);
    }

    private void OnFacetToggled(FacetValueViewModel value)
    {
        Query = Core.Search.Query.SetFilter(Query, value.Field, value.Value, value.IsSelected);
        SearchSoon();
    }

    /// <summary>
    /// Searches once the control that asked for it has finished handling its own change: the
    /// search rebuilds the very lists (facets, sort) that control lives in.
    /// </summary>
    private void SearchSoon() => Session.Dispatcher.Post(() => _ = SearchAsync());
}

/// <summary>The Library page: the mods on this computer.</summary>
public sealed partial class LibraryViewModel : ModListViewModel
{
    /// <summary>Creates the Library page model.</summary>
    public LibraryViewModel(ManagerSession session, DownloadsViewModel downloads)
        : base(session, downloads, SortOption.ForLibrary)
    {
    }

    /// <summary>Number of installed mods with a newer version on the Workshop.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdates))]
    public partial int UpdateCount { get; set; }

    /// <summary>True when at least one installed mod can be updated.</summary>
    public bool HasUpdates => UpdateCount > 0;

    /// <inheritdoc />
    public override Task SearchAsync()
    {
        Reload();
        return Task.CompletedTask;
    }

    /// <summary>Shows the current state of the library for the current query.</summary>
    public void Reload()
    {
        var manager = Session.Manager;
        var raw = Query;
        var parsed = Core.Search.Query.Parse(raw, DateTimeOffset.UtcNow);

        // Without search words there is no ranking to speak of; alphabetical is easiest to scan.
        if (!parsed.HasExplicitSort && parsed.Terms.Length == 0)
        {
            raw = Core.Search.Query.SetSort(raw, SortKey.Name);
        }

        var results = manager.State.Index.Search(raw, DateTimeOffset.UtcNow, 0, 5000);
        Show(results, "mod");
        UpdateCount = manager.State.Documents.Count(d => d.Outdated && d.Origin == ModOrigin.Managed);
        EmptyMessage = manager.Game is null
            ? "Choose your game folder in Settings to see your mods."
            : Core.Search.Query.IsEmpty(parsed)
                ? "No mods yet. Browse the Workshop, or add a mod from a folder or .zip file."
                : "No mods match this search. Check the spelling or remove a filter.";
    }

    /// <summary>Rescans the disk.</summary>
    [RelayCommand]
    public async Task RefreshAsync() =>
        await Session.RunBackgroundAsync("Scanning mods…", () => Session.Manager.Refresh(), LibraryState.Empty).ConfigureAwait(true);

    /// <summary>Asks Steam which installed mods have newer versions.</summary>
    [RelayCommand]
    public async Task CheckUpdatesAsync()
    {
        var updates = await Session.RunAsync("Checking for updates…", () => Session.Manager.CheckUpdatesAsync(), null!).ConfigureAwait(true);
        if (updates is null)
        {
            return;
        }

        Session.Notify(
            updates.Count == 0 ? NotificationKind.Success : NotificationKind.Info,
            updates.Count == 0 ? "Everything is up to date" : $"{updates.Count} update(s) available",
            updates.Count == 0 ? "" : string.Join(", ", updates.Take(5).Select(u => u.Title)) + (updates.Count > 5 ? "…" : ""));
    }

    /// <summary>Downloads every available update of managed mods.</summary>
    [RelayCommand]
    public void UpdateAll()
    {
        var ids = Session.Manager.State.Documents.Where(d => d.Outdated && d.Origin == ModOrigin.Managed).Select(d => d.Id).ToList();
        if (ids.Count > 0)
        {
            Downloads.EnqueueUpdate(ids, $"{ids.Count} update(s)");
        }
    }

    /// <summary>Adds a mod from a folder the user picks.</summary>
    [RelayCommand]
    public async Task ImportFolderAsync() => await ImportAsync(await Session.Picker.PickFolderAsync().ConfigureAwait(true)).ConfigureAwait(true);

    /// <summary>Adds a mod from a <c>.zip</c> file the user picks.</summary>
    [RelayCommand]
    public async Task ImportZipAsync() => await ImportAsync(await Session.Picker.PickFileAsync(".zip").ConfigureAwait(true)).ConfigureAwait(true);

    /// <summary>Installs a loose-file pack from a folder or <c>.zip</c> the user picks.</summary>
    [RelayCommand]
    public async Task InstallPackAsync()
    {
        var path = await Session.Picker.PickFileAsync(".zip").ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        var preview = await Session.RunBackgroundAsync("Reading the pack…", () => Session.Manager.InstallPack(path, dryRun: true), null!).ConfigureAwait(true);
        if (preview is null)
        {
            return;
        }

        var replaced = preview.Files.Count(f => f.ReplacedOriginal);
        var confirmed = await Session.Dialogs.ConfirmAsync(
            "Install this pack?",
            $"“{preview.Name}” copies {preview.Files.Count} file(s) into the game's media_soviet folder and replaces {replaced} existing file(s). Replaced files are backed up and restored when the pack is removed.",
            "Install").ConfigureAwait(true);

        if (confirmed && await Session.RunBackgroundAsync($"Installing {preview.Name}…", () => { Session.Manager.InstallPack(path); }).ConfigureAwait(true))
        {
            Session.Notify(NotificationKind.Success, $"Installed {preview.Name}");
        }
    }

    /// <summary>Enables every managed mod that is shown.</summary>
    [RelayCommand]
    public Task EnableShownAsync() => SetShownAsync(true);

    /// <summary>Disables every managed mod that is shown.</summary>
    [RelayCommand]
    public Task DisableShownAsync() => SetShownAsync(false);

    private async Task SetShownAsync(bool enable)
    {
        var ids = Items.Where(i => i.CanToggle && i.Doc.Enabled != enable).Select(i => i.Id).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var outcomes = await Session.RunBackgroundAsync(
            $"{(enable ? "Enabling" : "Disabling")} {ids.Count} mod(s)…", () => Session.Manager.SetEnabled(ids, enable), []).ConfigureAwait(true);
        var failed = outcomes.Where(o => !o.Success).ToList();
        if (failed.Count > 0)
        {
            Session.Notify(NotificationKind.Warning, $"{failed.Count} mod(s) could not be changed", failed[0].Message);
        }
    }

    private async Task ImportAsync(string? path)
    {
        if (path is null)
        {
            return;
        }

        var id = await Session.RunBackgroundAsync("Importing…", () => Session.Manager.ImportLocal(path), 0UL).ConfigureAwait(true);
        if (id != 0)
        {
            Session.Notify(NotificationKind.Success, $"Added {Session.Manager.TitleOf(id)}", "It is enabled and will load the next time the game starts.");
        }
    }
}

/// <summary>The Browse page: the Steam Workshop.</summary>
public sealed partial class BrowseViewModel : ModListViewModel
{
    private CancellationTokenSource? _current;

    /// <summary>Creates the Browse page model.</summary>
    public BrowseViewModel(ManagerSession session, DownloadsViewModel downloads)
        : base(session, downloads, SortOption.ForWorkshop)
    {
    }

    /// <summary>Current page, starting at 1.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageText), nameof(CanGoBack), nameof(CanGoForward))]
    public partial int Page { get; set; } = 1;

    /// <summary>Number of pages Steam reports.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageText), nameof(CanGoBack), nameof(CanGoForward))]
    public partial int PageCount { get; set; }

    /// <summary>True when Steam was unreachable and cached items are shown.</summary>
    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    /// <summary>A message to show above the results, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; set; } = "";

    /// <summary>True when <see cref="Notice"/> has text.</summary>
    public bool HasNotice => Notice.Length > 0;

    /// <summary>"Page 2 of 456".</summary>
    public string PageText => PageCount > 0 ? $"Page {Page:N0} of {PageCount:N0}" : "";

    /// <summary>True when there is an earlier page.</summary>
    public bool CanGoBack => Page > 1;

    /// <summary>True when there is a later page.</summary>
    public bool CanGoForward => Page < PageCount;

    /// <summary>True once the first search has run; the page searches when first shown.</summary>
    public bool HasLoaded { get; private set; }

    /// <inheritdoc />
    public override Task SearchAsync() => LoadAsync(1);

    /// <summary>Shows the next page of results.</summary>
    [RelayCommand]
    public Task NextPageAsync() => CanGoForward ? LoadAsync(Page + 1) : Task.CompletedTask;

    /// <summary>Shows the previous page of results.</summary>
    [RelayCommand]
    public Task PreviousPageAsync() => CanGoBack ? LoadAsync(Page - 1) : Task.CompletedTask;

    /// <summary>Re-evaluates installed state after the library changed, without asking Steam again.</summary>
    public void RefreshInstalledState()
    {
        if (HasLoaded && !IsLoading)
        {
            _ = LoadAsync(Page);
        }
    }

    private async Task LoadAsync(int page)
    {
        // A newer search replaces one that is still on its way.
        _current?.Cancel();
        var cancellation = _current = new CancellationTokenSource();
        var query = Query;
        IsLoading = true;

        try
        {
            var found = await Task.Run(() => Session.Manager.SearchWorkshopAsync(query, page, cancellation.Token), cancellation.Token).ConfigureAwait(true);
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            HasLoaded = true;
            Show(found.Results, "item");
            Page = found.Page;
            PageCount = found.PageCount;
            IsOffline = found.Offline;
            Notice = found.Notice;
            Summary = found.Offline
                ? $"{found.Results.Total:N0} item(s) from earlier sessions"
                : $"{found.TotalOnSteam:N0} item(s) on the Workshop";
            EmptyMessage = found.Offline
                ? "Nothing seen in earlier sessions matches. Connect to the internet to search the whole Workshop."
                : "No Workshop items match this search. Check the spelling or remove a filter.";
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer search.
        }
        catch (Exception ex) when (ex is ModManagerException or HttpRequestException or IOException)
        {
            Session.Notify(NotificationKind.Error, "The Workshop search failed", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_current, cancellation))
            {
                IsLoading = false;
            }
        }
    }
}
