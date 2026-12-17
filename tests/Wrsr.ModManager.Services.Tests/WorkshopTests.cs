using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;
using Wrsr.ModManager.Services.Workshop;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Services.Tests;

public sealed class WorkshopTests : IDisposable
{
    private readonly GameFixture _machine = new();
    private readonly FakeSteam _steam;
    private readonly HttpClient _http;

    public WorkshopTests()
    {
        _steam = _machine.Steam;
        _http = new HttpClient(_steam);
        _steam.Add(100, "Tram Depot", "Building", "Passenger station").Requires = [200, 300];
        _steam.Add(200, "Shared Textures", "Building");
        _steam.Add(300, "Tram Tatra T3", "Vehicle", "Tram").Dlc = ["Biomes"];
        _steam[300].Subscriptions = 5000;
        _steam[300].AuthorId = 76561198000000042;
        _steam[300].AuthorName = "Škoda Fan";
    }

    public void Dispose() => _machine.Dispose();

    private WorkshopCatalog Catalog(string apiKey = "") => new(_http, _machine.Paths.Cache, () => apiKey);

    [Fact]
    public async Task Details_are_fetched_without_a_key_and_unknown_ids_are_dropped()
    {
        var items = await new SteamWebApiClient(_http).GetDetailsAsync([100, 999, 300], TestContext.Current.CancellationToken);

        Assert.Equal([100UL, 300UL], items.Select(i => i.Id));
        var depot = items[0];
        Assert.Equal("Tram Depot", depot.Title);
        Assert.Equal(ModCategory.Building, depot.Category);
        Assert.Equal(["Building", "Passenger station"], depot.Tags);
        Assert.Equal(4096, depot.FileSizeBytes);
        Assert.Equal(_steam[100].Updated, depot.UpdatedUtc);
        Assert.Equal(ModCategory.Vehicle, items[1].Category);
    }

    [Fact]
    public async Task Details_are_requested_in_batches()
    {
        for (ulong id = 1000; id < 1250; id++)
        {
            _steam.Add(id, "Item " + id);
        }

        var items = await new SteamWebApiClient(_http).GetDetailsAsync(Enumerable.Range(1000, 250).Select(i => (ulong)i), TestContext.Current.CancellationToken);

        Assert.Equal(250, items.Count);
        Assert.Equal(3, _steam.Requests.Count);
    }

    [Fact]
    public async Task A_collection_is_expanded_and_a_plain_item_is_kept()
    {
        _steam.AddCollection(900, 100, 300);

        var expanded = await Catalog().ExpandCollectionsAsync([900, 200], TestContext.Current.CancellationToken);

        Assert.Equal([100UL, 300UL, 200UL], expanded);
    }

    [Fact]
    public async Task The_browse_page_is_read_with_authors_totals_and_paging()
    {
        for (ulong id = 1000; id < 1040; id++)
        {
            _steam.Add(id, "Filler " + id).Subscriptions = 10;
        }

        var reader = new WorkshopPageReader(_http);
        var first = await reader.BrowseAsync(new WorkshopQuery { PageSize = 30 }, TestContext.Current.CancellationToken);
        var second = await reader.BrowseAsync(new WorkshopQuery { PageSize = 30, Page = 2 }, TestContext.Current.CancellationToken);

        Assert.Equal(43, first.Total);
        Assert.Equal(2, first.PageCount);
        Assert.Equal(30, first.Items.Count);
        Assert.Equal(13, second.Items.Count);
        Assert.Equal(2, second.Page);

        var top = first.Items[0];
        Assert.Equal(300UL, top.Id);
        Assert.Equal("Škoda Fan", top.AuthorName);
        Assert.Equal(0.8, top.Score, 3);
        Assert.Equal(["Vehicle", "Tram"], top.Tags);
    }

    [Fact]
    public async Task Text_and_tags_are_sent_to_steam()
    {
        var page = await new WorkshopPageReader(_http).BrowseAsync(
            new WorkshopQuery { Text = "tram", RequiredTags = ["Vehicle"] },
            TestContext.Current.CancellationToken);

        Assert.Equal([300UL], page.Items.Select(i => i.Id));
        var url = Assert.Single(_steam.Requests);
        Assert.Contains("appid=784150", url);
        Assert.Contains("searchtext=tram", url);
        Assert.Contains("browsesort=textsearch", url);
        Assert.Contains("requiredtags%5B%5D=Vehicle", url);
    }

    [Fact]
    public void A_page_without_the_data_block_is_reported_as_unreadable()
    {
        Assert.Null(WorkshopPageReader.ParseBrowsePage("<html><body>Maintenance</body></html>", new WorkshopQuery()));
        Assert.Null(WorkshopPageReader.ParseBrowsePage("<script id=\"valve-ssr-data\">{not json</script>", new WorkshopQuery()));
        Assert.Null(WorkshopPageReader.ParseBrowsePage("<script id=\"valve-ssr-data\">{\"renderContext\":{\"queryData\":\"{\\\"queries\\\":[]}\"}}</script>", new WorkshopQuery()));
    }

    [Fact]
    public async Task Requirements_come_from_the_item_page_only()
    {
        var requirements = await new WorkshopPageReader(_http).GetRequirementsAsync(100, TestContext.Current.CancellationToken);
        var dlc = await new WorkshopPageReader(_http).GetRequirementsAsync(300, TestContext.Current.CancellationToken);

        // 999999 is linked elsewhere on the page and must not count as a requirement.
        Assert.Equal([200UL, 300UL], requirements.Items);
        Assert.Empty(requirements.Dlc);
        Assert.Empty(dlc.Items);
        Assert.Equal(["Biomes"], dlc.Dlc);
        Assert.Equal("Novak", requirements.AuthorName);
        Assert.Equal("Škoda Fan", dlc.AuthorName);
    }

    [Fact]
    public void The_author_is_read_from_the_recorded_page_markup()
    {
        // Trimmed from a real item page.
        const string html = """
            <div class="rightDetailsBlock"><div class="creatorsBlock">
            				<div data-panel="{&quot;flow-children&quot;:&quot;column&quot;}" class="friendBlock persona offline" data-miniprofile="43151572" >
            						<a class="friendBlockLinkOverlay" href="https://steamcommunity.com/id/brosencrantz"></a>
            			<div class="playerAvatar offline">
            				<img src="https://avatars.fastly.steamstatic.com/x_medium.jpg">
            			</div>
            			<div class="friendBlockContent">
            				Bro &amp; Sons<br>
            				<span class="friendSmallText">
            		Offline
            				</span>
            			</div>
            		</div>
            			</div>
            """;

        Assert.Equal("Bro & Sons", WorkshopPageReader.ParseRequirements(html).AuthorName);
        Assert.Equal("", WorkshopPageReader.ParseRequirements("<html></html>").AuthorName);
    }

    [Fact]
    public async Task Requirements_are_resolved_transitively_with_dependencies_first()
    {
        _steam.Add(400, "Tram Stop Pack").Requires = [100];
        var unknown = new List<ulong>();

        var resolved = await Catalog().ResolveWithRequirementsAsync([400, 555], unknown, TestContext.Current.CancellationToken);

        var order = resolved.Select(i => i.Id).ToList();
        Assert.Equal(4, order.Count);
        Assert.True(order.IndexOf(200) < order.IndexOf(100));
        Assert.True(order.IndexOf(300) < order.IndexOf(100));
        Assert.True(order.IndexOf(100) < order.IndexOf(400));
        Assert.Equal([555UL], unknown);
        Assert.Equal(["Biomes"], resolved.Single(i => i.Id == 300).RequiredDlc);
    }

    [Fact]
    public async Task Fetched_items_are_cached_on_disk_and_survive_a_restart()
    {
        var first = Catalog();
        await first.GetWithRequirementsAsync(100, TestContext.Current.CancellationToken);
        await first.BrowseAsync(new WorkshopQuery(), TestContext.Current.CancellationToken);
        var requestsBefore = _steam.Requests.Count;

        _steam.Offline = true;
        var second = Catalog();

        Assert.Equal(3, second.CachedItems.Count);
        Assert.Equal([200UL, 300UL], second.TryGetCached(100)!.RequiredItems);
        Assert.Equal("Škoda Fan", second.TryGetCached(300)!.AuthorName);

        // Fresh enough entries are served without touching the network.
        var cached = await second.GetItemsAsync([100, 300], TimeSpan.FromHours(1), TestContext.Current.CancellationToken);
        Assert.Equal(2, cached.Count);
        Assert.Equal(requestsBefore, _steam.Requests.Count);
    }

    [Fact]
    public async Task A_browse_result_never_erases_known_requirements()
    {
        var catalog = Catalog();
        await catalog.GetWithRequirementsAsync(100, TestContext.Current.CancellationToken);

        await catalog.BrowseAsync(new WorkshopQuery(), TestContext.Current.CancellationToken);

        Assert.Equal([200UL, 300UL], catalog.TryGetCached(100)!.RequiredItems);
    }

    [Fact]
    public async Task A_corrupt_cache_file_is_ignored()
    {
        GameFixture.Write(Path.Combine(_machine.Paths.Cache, "workshop.json"), "{ this is not json");

        var catalog = Catalog();

        Assert.Empty(catalog.CachedItems);
        Assert.Single(await catalog.GetItemsAsync([100], TimeSpan.Zero, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Network_failures_surface_as_workshop_errors()
    {
        _steam.Offline = true;

        await Assert.ThrowsAsync<WorkshopException>(() => new WorkshopPageReader(_http).BrowseAsync(new WorkshopQuery(), TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<WorkshopException>(() => new SteamWebApiClient(_http).GetDetailsAsync([100], TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("3814373926", 3814373926UL)]
    [InlineData("  3814373926 ", 3814373926UL)]
    [InlineData("https://steamcommunity.com/sharedfiles/filedetails/?id=3814373926", 3814373926UL)]
    [InlineData("https://steamcommunity.com/workshop/filedetails/?id=42&searchtext=tram", 42UL)]
    [InlineData("steamcommunity.com/sharedfiles/filedetails/?l=german&id=7", 7UL)]
    public void Item_references_are_understood(string text, ulong expected)
    {
        Assert.True(WorkshopCatalog.TryParseItemReference(text, out var id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("tram depot")]
    [InlineData("https://example.com/?id=5")]
    [InlineData("C:\\mods\\pack.zip")]
    [InlineData("-5")]
    public void Other_text_is_not_an_item_reference(string text)
    {
        Assert.False(WorkshopCatalog.TryParseItemReference(text, out _));
    }

    [Fact]
    public void A_search_query_is_translated_into_what_steam_can_filter()
    {
        var query = Query.Parse("tram \"distribution office\" -skin type:building tag:tram author:someone sort:updated", DateTimeOffset.UtcNow);

        var translated = QueryTranslator.Translate(query, page: 3);

        Assert.Equal("tram \"distribution office\"", translated.Text);
        Assert.Equal(["Building", "Tram"], translated.RequiredTags);
        Assert.Equal(WorkshopSort.LastUpdated, translated.Sort);
        Assert.Equal(3, translated.Page);
    }

    [Fact]
    public void Either_or_filters_are_left_to_the_local_filter()
    {
        var translated = QueryTranslator.Translate(Query.Parse("type:building,vehicle -type:script", DateTimeOffset.UtcNow), 1);

        Assert.Empty(translated.RequiredTags);
        Assert.Equal("", translated.Text);
    }
}

public sealed class SteamCmdTests : IDisposable
{
    private readonly GameFixture _machine = new();

    public void Dispose() => _machine.Dispose();

    private string Content(ulong id, bool withFiles = true)
    {
        var folder = Path.Combine(_machine.Root, "content", id.ToString());
        Directory.CreateDirectory(folder);
        if (withFiles)
        {
            File.WriteAllText(Path.Combine(folder, "workshopconfig.ini"), "$ITEM_ID " + id);
        }

        return folder;
    }

    [Fact]
    public void Output_is_matched_to_items()
    {
        var ok = Content(1);
        Content(4, withFiles: false);
        string[] lines =
        [
            "Connecting anonymously to Steam Public...OK",
            "Downloading item 1 ...",
            $"Success. Downloaded item 1 to \"{ok}\" (2048 bytes) ",
            "ERROR! Download item 2 failed (Access Denied).",
            "ERROR! Timeout downloading item 3",
            "Success. Downloaded item 4 to \"somewhere\" (0 bytes) ",
            "ERROR! Download item 6 failed (Failure).",
        ];

        var results = SteamCmdClient.ParseOutput(lines, [1, 2, 3, 4, 5, 6], Path.Combine(_machine.Root, "content"));

        Assert.Equal([true, false, false, false, false, false], results.Select(r => r.Success));
        Assert.Equal(ok, results[0].Path);
        Assert.Contains("anonymously", results[1].Error);
        Assert.Contains("Timed out", results[2].Error);
        Assert.Contains("no files", results[3].Error);
        Assert.Contains("did not report", results[4].Error);
        Assert.Contains("temporary", results[5].Error);
    }

    [Fact]
    public void A_failed_sign_in_explains_every_item()
    {
        var results = SteamCmdClient.ParseOutput(["Logging in user 'someone' to Steam Public...", "FAILED (Invalid Password) login"], [1, 2], _machine.Root);

        Assert.All(results, r => Assert.Contains("Signing in to Steam failed", r.Error));
    }

    [Fact]
    public async Task Downloading_runs_one_session_for_all_items()
    {
        _machine.Steam.Add(10, "Ten");
        _machine.Steam.Add(20, "Twenty").AccessDenied = true;
        var client = new SteamCmdClient(_machine.Paths.SteamCmd, new HttpClient(_machine.Steam), _machine.Steam.RunSteamCmdAsync);
        GameFixture.Write(client.ExecutablePath, "");
        var log = new List<string>();

        var results = await client.DownloadAsync([10, 20, 30], "", new SynchronousProgress(log.Add), TestContext.Current.CancellationToken);

        var args = Assert.Single(_machine.Steam.SteamCmdRuns);
        Assert.Equal("+force_install_dir", args[0]);
        Assert.Equal(["+login", "anonymous"], args[2..4]);
        Assert.Equal("+quit", args[^1]);
        Assert.Equal(3, args.Count(a => a == "+workshop_download_item"));

        Assert.True(results[0].Success);
        Assert.True(File.Exists(Path.Combine(results[0].Path, "workshopconfig.ini")));
        Assert.StartsWith(client.ContentFolder, results[0].Path);
        Assert.False(results[1].Success);
        Assert.False(results[2].Success);
        Assert.Contains(log, l => l.Contains("Success. Downloaded item 10"));
    }

    [Fact]
    public void The_sign_in_command_never_carries_a_password()
    {
        var client = new SteamCmdClient(_machine.Paths.SteamCmd, new HttpClient(_machine.Steam));

        var start = client.CreateLoginCommand(" player ");

        Assert.Equal(["+login", "player", "+quit"], start.ArgumentList);
        Assert.Equal(client.ExecutablePath, start.FileName);
    }

    private sealed class SynchronousProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
