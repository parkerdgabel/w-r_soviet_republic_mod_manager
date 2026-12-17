using Wrsr.ModManager.Core;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.ViewModels.Tests;

public sealed class FirstRunTests
{
    [Fact]
    public async Task Without_a_known_game_the_app_starts_on_the_first_run_page_with_detected_copies()
    {
        using var h = new ShellHarness(chooseGame: false);

        await h.Shell.InitializeAsync();

        Assert.True(h.Shell.NeedsFirstRun);
        var found = Assert.Single(h.Shell.FirstRun.Games);
        Assert.Equal("GOG", found.PlatformName);
        Assert.Equal(h.GameFolder, found.Path);
        Assert.True(h.Shell.FirstRun.CanContinue);

        h.Shell.FirstRun.Continue();

        Assert.False(h.Shell.NeedsFirstRun);
        Assert.StartsWith("GOG", h.Shell.GameSummary);
        Assert.True(h.Shell.CanLaunchGame);
        Assert.Equal(h.GameFolder, h.Manager.Settings.GamePath);
    }

    [Fact]
    public async Task Picking_a_folder_that_is_not_the_game_explains_why_and_stays_on_the_page()
    {
        using var h = new ShellHarness(chooseGame: false);
        await h.Shell.InitializeAsync();
        h.Picker.Folder = Directory.CreateDirectory(Path.Combine(h.Machine.Root, "empty")).FullName;

        await h.Shell.FirstRun.BrowseAsync();

        Assert.True(h.Shell.NeedsFirstRun);
        Assert.Contains("media_soviet", h.Shell.FirstRun.Error);
    }

    [Fact]
    public async Task A_remembered_game_skips_the_first_run_page()
    {
        using var h = new ShellHarness();

        await h.Shell.InitializeAsync();

        Assert.False(h.Shell.NeedsFirstRun);
        Assert.True(h.Shell.Library.IsEmpty);
        Assert.Contains("No mods yet", h.Shell.Library.EmptyMessage);
    }
}

public sealed class LibraryPageTests
{
    [Fact]
    public async Task Installing_from_the_download_queue_fills_the_library_and_enables_the_mods()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();

        await h.InstallAsync(100);

        // 100 requires 200, so both arrive.
        Assert.Equal([200UL, 100UL], h.Shell.Library.Items.Select(i => i.Id).ToArray());
        Assert.All(h.Shell.Library.Items, i => Assert.True(i.IsEnabled));
        Assert.True(Directory.Exists(h.Wip(100)));
        Assert.Equal("2 mods", h.Shell.Library.Summary);

        var job = Assert.Single(h.Shell.Downloads.Jobs);
        Assert.Equal(DownloadState.Done, job.State);
        Assert.Equal(0, h.Shell.ActiveDownloads);
    }

    [Fact]
    public async Task Typing_in_the_title_bar_filters_the_library_as_you_type_and_highlights_matches()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);

        h.Shell.Search.Text = "tatr";

        var item = Assert.Single(h.Shell.Library.Items);
        Assert.Equal(300UL, item.Id);
        Assert.Contains(item.TitleSegments, s => s.IsMatch && s.Text == "Tatra");
        Assert.Equal("1 mod", h.Shell.Library.Summary);

        h.Shell.Search.Clear();
        Assert.Equal(3, h.Shell.Library.Items.Count);
    }

    [Fact]
    public async Task Ticking_a_facet_edits_the_query_and_the_search_box_shows_it()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);

        var types = h.Shell.Library.Facets.Single(f => f.Field == "type");
        var vehicles = types.Values.Single(v => v.Value == "vehicle");
        Assert.Equal(1, vehicles.Count);

        vehicles.IsSelected = true;

        Assert.Equal("type:vehicle", h.Shell.Library.Query);
        Assert.Equal("type:vehicle", h.Shell.Search.Text);
        Assert.Equal(300UL, Assert.Single(h.Shell.Library.Items).Id);
        Assert.True(h.Shell.Library.Facets.Single(f => f.Field == "type").Values.Single(v => v.Value == "vehicle").IsSelected);

        await h.Shell.Library.ClearFiltersAsync();
        Assert.Equal(3, h.Shell.Library.Items.Count);
        Assert.Equal("", h.Shell.Search.Text);
    }

    [Fact]
    public async Task A_misspelt_search_still_finds_the_mod_and_nonsense_explains_the_empty_list()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);

        await h.Shell.Library.SearchAsync("tarta");

        // Typo tolerance finds the mod straight away rather than making the user click a correction.
        Assert.Equal(300UL, Assert.Single(h.Shell.Library.Items).Id);
        Assert.Contains(h.LibraryItem(300).TitleSegments, s => s.IsMatch && s.Text == "Tatra");

        await h.Shell.Library.SearchAsync("zzzzqq");
        Assert.True(h.Shell.Library.IsEmpty);
        Assert.Contains("No mods match", h.Shell.Library.EmptyMessage);
    }

    [Fact]
    public async Task Switching_a_mod_off_and_on_removes_and_restores_it_in_the_game_folder()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);

        var item = h.LibraryItem(300);
        Assert.True(item.CanToggle);
        item.IsEnabled = false;
        await h.Shell.Library.SetEnabledAsync(item);

        Assert.False(Directory.Exists(h.Wip(300)));
        Assert.False(h.LibraryItem(300).IsEnabled);
        Assert.Equal("Disabled", h.LibraryItem(300).StateText);

        item = h.LibraryItem(300);
        item.IsEnabled = true;
        await h.Shell.Library.SetEnabledAsync(item);

        Assert.True(Directory.Exists(h.Wip(300)));
        Assert.True(h.LibraryItem(300).IsEnabled);
    }

    [Fact]
    public async Task Sorting_through_the_sort_box_rewrites_the_query()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);

        h.Shell.Library.SelectedSort = h.Shell.Library.SortOptions.Single(o => o.Key == Core.Search.SortKey.Size);

        Assert.Equal("sort:size", h.Shell.Library.Query);
        Assert.Equal(Core.Search.SortKey.Size, h.Shell.Library.SelectedSort.Key);
    }

    [Fact]
    public async Task Removing_asks_first_and_names_the_saves_that_use_the_mod()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        GameFixture.WriteSave(h.GameFolder, "Republic One", 300);
        await h.Shell.Library.RefreshAsync();

        h.Dialogs.ConfirmAnswer = false;
        await h.Shell.Library.RemoveAsync(h.LibraryItem(300));
        Assert.Single(h.Shell.Library.Items);
        Assert.Contains("Republic One", Assert.Single(h.Dialogs.Confirmations));

        h.Dialogs.ConfirmAnswer = true;
        await h.Shell.Library.RemoveAsync(h.LibraryItem(300));
        Assert.Empty(h.Shell.Library.Items);
        Assert.False(Directory.Exists(h.Wip(300)));
    }

    [Fact]
    public async Task A_folder_copied_into_workshop_wip_by_hand_can_be_adopted()
    {
        using var h = new ShellHarness();
        GameFixture.WriteMod(h.Wip(300), 300, "Tatra T3 Tram", "WORKSHOP_ITEMTYPE_VEHICLE");
        await h.Shell.InitializeAsync();

        var item = h.LibraryItem(300);
        Assert.True(item.CanAdopt);
        Assert.False(item.CanToggle);

        await h.Shell.Library.AdoptAsync(item);

        item = h.LibraryItem(300);
        Assert.True(item.CanToggle);
        Assert.True(item.IsEnabled);
        Assert.True(GameFixture.IsLink(h.Wip(300)));
    }

    [Fact]
    public async Task Updates_show_a_badge_and_update_all_brings_the_mods_up_to_date()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        Assert.Equal(0, h.Shell.UpdateCount);

        h.Steam[300].Updated = h.Steam[300].Updated.AddDays(10);
        await h.Shell.Library.CheckUpdatesAsync();

        Assert.Equal(1, h.Shell.UpdateCount);
        Assert.True(h.Shell.Library.HasUpdates);
        Assert.True(h.LibraryItem(300).IsOutdated);
        Assert.Contains(h.Notices, n => n.Contains("1 update(s) available"));

        h.Shell.Library.UpdateAll();
        await h.Shell.Downloads.WhenIdleAsync();

        Assert.Equal(0, h.Shell.UpdateCount);
        Assert.False(h.LibraryItem(300).IsOutdated);
    }

    [Fact]
    public async Task Importing_a_folder_adds_a_local_mod()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        h.Picker.Folder = GameFixture.WriteMod(Path.Combine(h.Machine.Root, "downloads", "my-mod"), 0, "Home Made Kiosk");

        await h.Shell.Library.ImportFolderAsync();

        var item = Assert.Single(h.Shell.Library.Items);
        Assert.Equal("Home Made Kiosk", item.Title);
        Assert.True(item.IsEnabled);
        Assert.False(item.CanInstall);
    }
}

public sealed class BrowsePageTests
{
    [Fact]
    public async Task Opening_the_browse_page_loads_the_workshop_and_search_goes_to_steam()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);

        h.Shell.Navigate(AppPage.Browse);
        await WaitAsync(() => h.Shell.Browse.HasLoaded && !h.Shell.Browse.IsLoading);

        Assert.Equal(4, h.Shell.Browse.Items.Count);
        Assert.Contains("Workshop", h.Shell.Search.Placeholder);
        Assert.True(h.Shell.Browse.Items.Single(i => i.Id == 300).IsInstalled);
        Assert.True(h.Shell.Browse.Items.Single(i => i.Id == 310).CanInstall);

        h.Shell.Search.Text = "tatra";
        // Typing alone does not query Steam; only submitting does.
        Assert.Equal(4, h.Shell.Browse.Items.Count);
        h.Shell.Search.Submit();
        await WaitAsync(() => h.Shell.Browse.Items.Count == 2);

        Assert.Equal([300UL, 310UL], h.Shell.Browse.Items.Select(i => i.Id).Order().ToArray());
        Assert.Contains("tatra", h.Manager.Settings.SearchHistory);
    }

    [Fact]
    public async Task Installing_from_browse_marks_the_item_installed_without_another_search()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        h.Shell.Navigate(AppPage.Browse);
        await WaitAsync(() => h.Shell.Browse.HasLoaded && !h.Shell.Browse.IsLoading);

        h.Shell.Browse.Install(h.Shell.Browse.Items.Single(i => i.Id == 310));
        await h.Shell.Downloads.WhenIdleAsync();
        await WaitAsync(() => !h.Shell.Browse.IsLoading && h.Shell.Browse.Items.Any(i => i.Id == 310 && i.IsInstalled));

        Assert.True(Directory.Exists(h.Wip(310)));
    }

    [Fact]
    public async Task Without_a_connection_browse_says_so_and_shows_what_it_remembers()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        h.Steam.Offline = true;

        await h.Shell.Browse.SearchAsync("tatra");

        Assert.True(h.Shell.Browse.IsOffline);
        Assert.True(h.Shell.Browse.HasNotice);
        Assert.Contains(h.Shell.Browse.Items, i => i.Id == 300);
    }

    [Fact]
    public async Task The_details_pane_shows_description_facts_and_requirements_with_their_state()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.Shell.Browse.SearchAsync("depot");
        var details = h.Shell.Browse.Details;

        await details.LoadAsync(h.Shell.Browse.Items.Single(i => i.Id == 100));

        Assert.True(details.HasItem);
        Assert.Contains(details.Description, run => run.Bold && run.Text == "depot");
        Assert.Contains(details.Facts, f => f.Label == "Type" && f.Value == "Building");
        var requirement = Assert.Single(details.Requirements);
        Assert.Equal(200UL, requirement.Id);
        Assert.Equal("Shared Textures", requirement.Title);
        Assert.False(requirement.IsSatisfied);
        Assert.True(details.CanInstallRequirements);

        details.InstallRequirements();
        await h.Shell.Downloads.WhenIdleAsync();
        await details.LoadAsync(h.Shell.Browse.Items.Single(i => i.Id == 100));

        Assert.True(Assert.Single(details.Requirements).IsSatisfied);
    }

    [Fact]
    public async Task Opening_the_workshop_page_hands_the_item_url_to_the_launcher()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.Shell.Browse.SearchAsync("");

        h.Shell.Browse.OpenWorkshopPage(h.Shell.Browse.Items.Single(i => i.Id == 310));

        Assert.Equal("https://steamcommunity.com/sharedfiles/filedetails/?id=310", Assert.Single(h.Launcher.Urls));
    }

    internal static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the view model did not reach the expected state in time");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}

public sealed class SearchBoxTests
{
    [Fact]
    public async Task Suggestions_complete_fields_values_and_titles()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);

        h.Shell.Search.Text = "ty";
        Assert.Contains(h.Shell.Search.Suggestions, s => s.Text == "type:");

        h.Shell.Search.Text = "type:v";
        Assert.Contains(h.Shell.Search.Suggestions, s => s.Text.Trim() == "type:vehicle");

        h.Shell.Search.Text = "tat";
        Assert.Contains(h.Shell.Search.Suggestions, s => s.Text.Contains("Tatra T3 Tram", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Accepting_a_field_suggestion_keeps_typing_and_a_value_suggestion_searches()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);
        var submitted = new List<string>();
        h.Shell.Search.Submitted += (_, text) => submitted.Add(text);

        h.Shell.Search.Accept(new SuggestionItem("type:", "type:", "", ""));
        Assert.Empty(submitted);

        h.Shell.Search.Accept(new SuggestionItem("type:vehicle", "type:vehicle", "", ""));
        Assert.Equal(["type:vehicle"], submitted);
        Assert.Equal(300UL, Assert.Single(h.Shell.Library.Items).Id);
    }

    [Fact]
    public async Task Searches_can_be_saved_run_again_and_deleted()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);

        h.Shell.Search.Text = "type:vehicle is:enabled";
        h.Dialogs.PromptAnswers.Enqueue("My vehicles");
        await h.Shell.Search.SaveCurrentAsync();

        var saved = Assert.Single(h.Shell.Search.SavedSearches);
        Assert.Equal("My vehicles", saved.Name);

        h.Shell.Search.Clear();
        h.Shell.Search.RunSaved(saved);
        Assert.Equal(300UL, Assert.Single(h.Shell.Library.Items).Id);

        h.Shell.Search.DeleteSaved(saved);
        Assert.Empty(h.Shell.Search.SavedSearches);
        Assert.Empty(h.Machine.CreateManager().Settings.SavedSearches);
    }

    [Fact]
    public async Task A_search_from_another_page_lands_on_the_library()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);
        h.Shell.Navigate(AppPage.Profiles);

        h.Shell.Search.Text = "depot";
        h.Shell.Search.Submit();

        Assert.Equal(AppPage.Library, h.Shell.CurrentPage);
        Assert.Equal("depot", h.Shell.Search.Text);
        Assert.Equal(100UL, Assert.Single(h.Shell.Library.Items).Id);
    }
}
