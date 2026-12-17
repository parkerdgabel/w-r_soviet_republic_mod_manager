using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Library;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Services.Tests;

/// <summary>End-to-end flows through the facade, on a GOG-style copy of the game.</summary>
public sealed class ManagerTests : IDisposable
{
    private static readonly DateTimeOffset June = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly GameFixture _machine = new();
    private readonly string _gameFolder;
    private readonly ModManagerService _manager;

    public ManagerTests()
    {
        _gameFolder = _machine.AddStandaloneGame();
        _machine.RegisterGog(_gameFolder);
        var steam = _machine.Steam;
        steam.Add(100, "Tram Depot", "Building", "Depot").Requires = [200];
        steam[100].AuthorName = "Tramwayman";
        steam[100].AuthorId = 76561198000000100;
        steam.Add(200, "Shared Textures", "Building");
        steam.Add(300, "Tatra T3 Tram", "Vehicle", "Tram").ItemType = "WORKSHOP_ITEMTYPE_VEHICLE";
        steam.Add(400, "Members Only Bus", "Vehicle", "Bus").AccessDenied = true;

        _manager = _machine.CreateManager();
        _manager.EnsureGame();
    }

    public void Dispose() => _machine.Dispose();

    private string Wip(ulong id) => Path.Combine(_gameFolder, "media_soviet", "workshop_wip", id.ToString());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_detected_game_is_selected_and_remembered()
    {
        Assert.Equal(StorePlatform.Gog, _manager.Game!.Platform);

        var restarted = _machine.CreateManager();

        Assert.Equal(_gameFolder, restarted.Game!.RootPath);
        Assert.Equal(StorePlatform.Gog, restarted.Game.Platform);
    }

    [Fact]
    public void Choosing_a_folder_that_is_not_the_game_is_refused_with_a_reason()
    {
        var error = Assert.Throws<ModManagerException>(() => _manager.UseGame(_machine.Home));

        Assert.Contains("does not look like a copy of the game", error.Message);
        Assert.Equal(_gameFolder, _manager.Game!.RootPath);
    }

    [Fact]
    public async Task Installing_downloads_requirements_and_enables_everything()
    {
        var results = await _manager.InstallAsync([100], cancellationToken: Token);

        Assert.Equal([(200UL, InstallStatus.Installed, false), (100UL, InstallStatus.Installed, true)], results.Select(r => (r.Id, r.Status, r.Requested)));
        Assert.True(File.Exists(Path.Combine(Wip(100), "workshopconfig.ini")));
        Assert.True(File.Exists(Path.Combine(Wip(200), "workshopconfig.ini")));
        Assert.Equal([100UL, 200UL], _manager.EnabledMods());
        Assert.Equal(June, _manager.State.InstalledVersions[100]);

        var depot = _manager.State.Mods.Single(m => m.Id == 100);
        Assert.Equal(ModOrigin.Managed, depot.Origin);
        Assert.Equal(ModCategory.Building, depot.Category);
        Assert.Empty(_manager.State.Issues);
    }

    [Fact]
    public async Task Installing_can_leave_mods_disabled_and_skip_requirements()
    {
        var results = await _manager.InstallAsync([100], enable: false, includeRequirements: false, cancellationToken: Token);

        Assert.Equal(100UL, Assert.Single(results).Id);
        Assert.True(_manager.Library.Contains(100));
        Assert.False(_manager.Library.Contains(200));
        Assert.Empty(_manager.EnabledMods());
        Assert.False(Directory.Exists(Wip(100)));
    }

    [Fact]
    public async Task Installing_twice_downloads_once()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);

        var second = await _manager.InstallAsync([300], cancellationToken: Token);

        Assert.Equal(InstallStatus.UpToDate, Assert.Single(second).Status);
        Assert.Single(_machine.Steam.SteamCmdRuns);
    }

    [Fact]
    public async Task A_collection_installs_its_items()
    {
        _machine.Steam.AddCollection(900, 300, 200);

        var results = await _manager.InstallAsync([900], cancellationToken: Token);

        Assert.Equal([200UL, 300UL], results.Select(r => r.Id).Order());
        Assert.All(results, r => Assert.True(r.Requested));
        Assert.Equal([200UL, 300UL], _manager.EnabledMods());
    }

    [Fact]
    public async Task Failures_are_reported_per_item_with_advice()
    {
        var results = await _manager.InstallAsync([400, 300, 555], cancellationToken: Token);

        var byId = results.ToDictionary(r => r.Id);
        Assert.Equal(InstallStatus.Installed, byId[300].Status);
        Assert.Equal(InstallStatus.NotFound, byId[555].Status);
        Assert.Equal(InstallStatus.Failed, byId[400].Status);
        Assert.Contains("steamcmd login", byId[400].Message);
        Assert.Equal([300UL], _manager.EnabledMods());
    }

    [Fact]
    public async Task Installing_while_offline_fails_with_a_clear_message()
    {
        _machine.Steam.Offline = true;

        var error = await Assert.ThrowsAsync<ModManagerException>(() => _manager.InstallAsync([100], cancellationToken: Token));

        Assert.Contains("could not be reached", error.Message);
        Assert.Empty(_manager.Library.Ids());
    }

    [Fact]
    public async Task An_update_is_found_downloaded_and_stays_enabled()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);
        Assert.Empty(await _manager.CheckUpdatesAsync(Token));

        _machine.Steam[300].Updated = June.AddDays(10);
        var update = Assert.Single(await _manager.CheckUpdatesAsync(Token));
        Assert.Equal((300UL, June, June.AddDays(10)), (update.Id, update.InstalledUtc, update.AvailableUtc));
        Assert.Contains(_manager.State.Issues, i => i.Code == "OUTDATED");
        Assert.Equal([300UL], _manager.SearchLibrary("is:outdated").Hits.Select(h => h.Doc.Id));

        var results = await _manager.UpdateAsync(cancellationToken: Token);

        Assert.Equal(InstallStatus.Updated, Assert.Single(results).Status);
        Assert.Equal(June.AddDays(10).ToUnixTimeSeconds().ToString(), File.ReadAllText(Path.Combine(Wip(300), "version.txt")));
        Assert.Equal([300UL], _manager.EnabledMods());
        Assert.Empty(await _manager.CheckUpdatesAsync(Token));
        Assert.DoesNotContain(_manager.State.Issues, i => i.Code == "OUTDATED");
    }

    [Fact]
    public async Task An_update_refreshes_copies_too()
    {
        _manager.Settings.DeployMode = DeployMode.Copy;
        await _manager.InstallAsync([300], cancellationToken: Token);
        _machine.Steam[300].Updated = June.AddDays(3);

        await _manager.UpdateAsync([300], cancellationToken: Token);

        Assert.False(DirectoryLink.IsLink(Wip(300)));
        Assert.Equal(June.AddDays(3).ToUnixTimeSeconds().ToString(), File.ReadAllText(Path.Combine(Wip(300), "version.txt")));
    }

    [Fact]
    public async Task Asking_to_update_a_current_mod_says_so()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);

        var result = Assert.Single(await _manager.UpdateAsync([300], cancellationToken: Token));

        Assert.Equal(InstallStatus.UpToDate, result.Status);
        Assert.Equal("Tatra T3 Tram", result.Title);
    }

    [Fact]
    public async Task Enabling_and_disabling_only_touch_the_named_mods()
    {
        await _manager.InstallAsync([100, 300], enable: false, cancellationToken: Token);

        Assert.All(_manager.SetEnabled([100, 300], true), o => Assert.True(o.Success, o.Message));
        var disabled = _manager.SetEnabled([100], false);

        Assert.True(Assert.Single(disabled).Success);
        Assert.Equal([300UL], _manager.EnabledMods());
        Assert.False(Directory.Exists(Wip(100)));
        Assert.True(Directory.Exists(Wip(300)));
    }

    [Fact]
    public async Task A_dry_run_reports_without_changing_anything()
    {
        await _manager.InstallAsync([300], enable: false, cancellationToken: Token);

        var outcome = Assert.Single(_manager.SetEnabled([300], true, dryRun: true));

        Assert.True(outcome.Success);
        Assert.StartsWith("Would ", outcome.Message);
        Assert.Empty(_manager.EnabledMods());
    }

    [Fact]
    public async Task Disabling_a_requirement_is_flagged_by_the_health_check()
    {
        await _manager.InstallAsync([100], cancellationToken: Token);

        _manager.SetEnabled([200], false);

        var issue = Assert.Single(_manager.State.Issues, i => i.Code == "DISABLED_DEPENDENCY");
        Assert.Contains(100UL, issue.ModIds);
        Assert.Equal([100UL], _manager.SearchLibrary("is:missing-deps").Hits.Select(h => h.Doc.Id));
    }

    [Fact]
    public async Task Profiles_switch_the_whole_set_of_enabled_mods()
    {
        await _manager.InstallAsync([100, 300], cancellationToken: Token);
        _manager.SaveCurrentAsProfile("Everything", "All three");
        _manager.SetEnabled([100, 200], false);
        _manager.SaveCurrentAsProfile("Trams only");

        _manager.ApplyProfile("Everything");
        Assert.Equal([100UL, 200UL, 300UL], _manager.EnabledMods());
        Assert.Equal("Everything", _manager.Settings.ActiveProfile);

        var preview = _manager.ApplyProfile("Trams only", dryRun: true);
        Assert.Equal(2, preview.Count);
        Assert.Equal([100UL, 200UL, 300UL], _manager.EnabledMods());

        _manager.ApplyProfile("Trams only");
        Assert.Equal([300UL], _manager.EnabledMods());

        Assert.Throws<ModManagerException>(() => _manager.ApplyProfile("Nope"));
        Assert.Equal(["Everything", "Trams only"], _manager.Profiles.List().Select(p => p.Name));
    }

    [Fact]
    public void A_hand_copied_folder_can_be_adopted_and_then_toggled()
    {
        GameFixture.WriteMod(Wip(777), 777, "Hand copied");
        _manager.Refresh();
        var refusal = Assert.Single(_manager.SetEnabled([777], false));
        Assert.False(refusal.Success);
        Assert.Contains("Adopt", refusal.Message);

        var id = _manager.Adopt("777");

        Assert.Equal(777UL, id);
        var mod = _manager.State.Mods.Single(m => m.Id == 777);
        Assert.Equal(ModOrigin.Managed, mod.Origin);
        Assert.True(mod.Enabled);
        Assert.True(DirectoryLink.IsLink(Wip(777)));

        Assert.True(Assert.Single(_manager.SetEnabled([777], false)).Success);
        Assert.False(Directory.Exists(Wip(777)));
        Assert.True(_manager.Library.Contains(777));
    }

    [Fact]
    public void Adopting_rejects_paths_outside_workshop_wip()
    {
        Assert.Throws<InvalidDataException>(() => _manager.Adopt("../save"));
        Assert.Throws<ModManagerException>(() => _manager.Adopt("12345"));
    }

    [Fact]
    public async Task Removing_a_mod_disables_it_first()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);

        _manager.Remove(300);

        Assert.False(Directory.Exists(Wip(300)));
        Assert.False(_manager.Library.Contains(300));
        Assert.Empty(_manager.State.Mods);
        Assert.Throws<ModManagerException>(() => _manager.Remove(300));
    }

    [Fact]
    public void Importing_a_local_folder_adds_and_enables_it()
    {
        var source = GameFixture.WriteMod(Path.Combine(_machine.Root, "downloads", "cool-mod"), 0, "Cool Mod");

        var id = _manager.ImportLocal(source);

        Assert.True(ModManagerService.IsLocalId(id));
        Assert.Equal([id], _manager.EnabledMods());
        Assert.Throws<ModManagerException>(() => _manager.ImportLocal(Path.Combine(_machine.Root, "missing.zip")));
    }

    [Fact]
    public async Task Library_search_understands_the_query_language()
    {
        await _manager.InstallAsync([100, 300], cancellationToken: Token);
        _manager.SetEnabled([300], false);

        Assert.Equal([300UL], _manager.SearchLibrary("tatra").Hits.Select(h => h.Doc.Id));
        Assert.Equal([300UL], _manager.SearchLibrary("type:vehicle").Hits.Select(h => h.Doc.Id));
        Assert.Equal([300UL], _manager.SearchLibrary("is:disabled").Hits.Select(h => h.Doc.Id));
        Assert.Equal([100UL, 200UL], _manager.SearchLibrary("is:enabled sort:name").Hits.Select(h => h.Doc.Id).Order());
        Assert.Equal([100UL], _manager.SearchLibrary("author:tramwayman depot").Hits.Select(h => h.Doc.Id));
        Assert.Equal([300UL], _manager.SearchLibrary("tarta").Hits.Select(h => h.Doc.Id));
    }

    [Fact]
    public async Task Workshop_search_marks_what_is_installed_and_filters_the_page()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);

        var all = await _manager.SearchWorkshopAsync("", cancellationToken: Token);
        Assert.False(all.Offline);
        Assert.Equal(4, all.TotalOnSteam);
        Assert.Equal(4, all.Results.Total);
        Assert.True(all.Results.Hits.Single(h => h.Doc.Id == 300).Doc.Installed);
        Assert.False(all.Results.Hits.Single(h => h.Doc.Id == 100).Doc.Installed);

        var trams = await _manager.SearchWorkshopAsync("tram type:vehicle", cancellationToken: Token);
        Assert.Equal([300UL], trams.Results.Hits.Select(h => h.Doc.Id));

        var notInstalled = await _manager.SearchWorkshopAsync("-is:installed -bus", cancellationToken: Token);
        Assert.Equal([100UL, 200UL], notInstalled.Results.Hits.Select(h => h.Doc.Id).Order());
        Assert.Contains("hidden by filters", notInstalled.Notice);
    }

    [Fact]
    public async Task Workshop_search_falls_back_to_items_seen_before_when_offline()
    {
        await _manager.SearchWorkshopAsync("", cancellationToken: Token);
        _machine.Steam.Offline = true;

        var results = await _manager.SearchWorkshopAsync("tram", cancellationToken: Token);

        Assert.True(results.Offline);
        Assert.Contains("could not be reached", results.Notice);
        Assert.Equal([100UL, 300UL], results.Results.Hits.Select(h => h.Doc.Id).Order());
        Assert.Equal([100UL], (await _manager.SearchWorkshopAsync("author:tramwayman", cancellationToken: Token)).Results.Hits.Select(h => h.Doc.Id));
    }

    [Fact]
    public async Task Searching_everything_ranks_installed_and_workshop_items_together()
    {
        _manager.ImportLocal(GameFixture.WriteMod(Path.Combine(_machine.Root, "downloads", "local"), 0, "My Tram Livery"));

        var results = await _manager.SearchEverythingAsync("tram", cancellationToken: Token);

        Assert.Equal(3, results.Results.Total);
        Assert.Contains(results.Results.Hits, h => h.Doc.Installed && h.Doc.Title == "My Tram Livery");
        Assert.Contains(results.Results.Hits, h => !h.Doc.Installed && h.Doc.Id == 100);
    }

    [Fact]
    public async Task Suggestions_and_history_work_through_the_facade()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);
        _manager.RememberSearch("type:vehicle tram");

        Assert.Contains(_manager.Suggest("ty"), s => s.Text.StartsWith("type:", StringComparison.Ordinal));
        Assert.Contains(_manager.Suggest("tat"), s => s.Text.Contains("tatra", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["type:vehicle tram"], _machine.CreateManager().Settings.SearchHistory);
    }

    [Fact]
    public async Task Saves_are_checked_against_the_installed_mods()
    {
        await _manager.InstallAsync([300], cancellationToken: Token);
        GameFixture.WriteSave(_gameFolder, "Republic 1960", 300, 100);
        _manager.Refresh();

        var save = Assert.Single(_manager.State.Saves);
        Assert.Equal("Republic 1960", save.Name);
        Assert.Equal([100UL, 300UL], save.RequiredMods.Order());
        var issue = Assert.Single(_manager.State.Issues, i => i.Code == "SAVE_MISSING_MODS");
        Assert.Equal([100UL], issue.ModIds);
    }

    [Fact]
    public void Loose_packs_overlay_game_files_and_restore_them_on_removal()
    {
        var original = Path.Combine(_gameFolder, "media_soviet", "sovietconfig.ini");
        var pack = Path.Combine(_machine.Root, "downloads", "HD Roads");
        GameFixture.Write(Path.Combine(pack, "media_soviet", "sovietconfig.ini"), "modded");
        GameFixture.Write(Path.Combine(pack, "media_soviet", "textures", "road.dds"), "pixels");

        var preview = _manager.InstallPack(pack, dryRun: true);
        Assert.Equal(2, preview.Files.Count);
        Assert.Equal("$VERSION 1\n", File.ReadAllText(original));

        _manager.InstallPack(pack);

        Assert.Equal("modded", File.ReadAllText(original));
        var mod = _manager.State.Mods.Single(m => m.Origin == ModOrigin.LoosePack);
        Assert.Equal(("HD Roads", ModCategory.LoosePack, 2), (mod.Title, mod.Category, mod.FileCount));
        Assert.Equal([mod.Id], _manager.SearchLibrary("type:loose-pack").Hits.Select(h => h.Doc.Id));
        Assert.Throws<ModManagerException>(() => _manager.InstallPack(pack));

        _manager.Remove(mod.Id);

        Assert.Equal("$VERSION 1\n", File.ReadAllText(original));
        Assert.False(Directory.Exists(Path.Combine(_gameFolder, "media_soviet", "textures")));
        Assert.Empty(_manager.State.Mods);
    }

    [Fact]
    public async Task Metadata_refresh_fills_in_authors_and_survives_being_offline()
    {
        GameFixture.WriteMod(Wip(100), 100, "Tram Depot");
        _manager.Refresh();
        Assert.Equal("", _manager.State.Documents.Single().Author);

        Assert.True(await _manager.RefreshMetadataAsync(TimeSpan.Zero, includeRequirements: true, Token));

        Assert.Equal("Tram Depot", _manager.State.Documents.Single().Title);
        Assert.Contains(_manager.State.Issues, i => i.Code == "MISSING_DEPENDENCY");

        _machine.Steam.Offline = true;
        Assert.False(await _manager.RefreshMetadataAsync(TimeSpan.Zero, cancellationToken: Token));
        Assert.Contains(_manager.State.Issues, i => i.Code == "MISSING_DEPENDENCY");
    }
}

/// <summary>Flows that only exist next to a Steam client.</summary>
public sealed class SteamCopyTests : IDisposable
{
    private static readonly DateTimeOffset May = new(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly GameFixture _machine = new();
    private readonly ModManagerService _manager;

    public SteamCopyTests()
    {
        _machine.AddSteamGame();
        _machine.AddSubscription(100, "Tram Depot", May);
        _machine.Steam.Add(100, "Tram Depot", "Building").Updated = May;
        _manager = _machine.CreateManager();
        _manager.EnsureGame();
    }

    public void Dispose() => _machine.Dispose();

    [Fact]
    public void Subscriptions_are_listed_as_enabled_and_cannot_be_toggled()
    {
        var mod = Assert.Single(_manager.State.Mods);
        Assert.Equal((ModOrigin.SteamSubscribed, true), (mod.Origin, mod.Enabled));
        Assert.Equal(GameFixture.LocalSteamUser, _manager.State.LocalSteamUser);

        var refusal = Assert.Single(_manager.SetEnabled([100], false));

        Assert.False(refusal.Success);
        Assert.Contains("Unsubscribe in Steam", refusal.Message);
        Assert.Throws<ModManagerException>(() => _manager.Remove(100));
    }

    [Fact]
    public async Task Installing_a_subscribed_item_is_left_to_steam()
    {
        var result = Assert.Single(await _manager.InstallAsync([100], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(InstallStatus.ManagedBySteam, result.Status);
        Assert.Empty(_machine.Steam.SteamCmdRuns);
    }

    [Fact]
    public async Task Updates_of_subscriptions_are_reported_but_not_downloaded()
    {
        _machine.Steam[100].Updated = May.AddDays(5);

        var update = Assert.Single(await _manager.CheckUpdatesAsync(TestContext.Current.CancellationToken));
        var result = Assert.Single(await _manager.UpdateAsync(cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal(ModOrigin.SteamSubscribed, update.Origin);
        Assert.Equal(InstallStatus.ManagedBySteam, result.Status);
        Assert.Empty(_machine.Steam.SteamCmdRuns);
    }

    [Fact]
    public void A_converted_subscription_cannot_be_enabled_while_still_subscribed()
    {
        _manager.ConvertSubscription(100);

        Assert.True(_manager.Library.Contains(100));
        Assert.Equal(May, _manager.Library.ReadMetadata(100).WorkshopUpdatedUtc);
        Assert.False(_manager.State.Mods.Single(m => m.Origin == ModOrigin.Managed).Enabled);

        var outcome = Assert.Single(_manager.SetEnabled([100], true));
        Assert.False(outcome.Success);
        Assert.Contains("twice", outcome.Message);
        Assert.Throws<ModManagerException>(() => _manager.ConvertSubscription(200));
    }
}
