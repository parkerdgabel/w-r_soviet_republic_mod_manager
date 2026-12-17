using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Wrsr.ModManager.TestSupport;

/// <summary>One item of the fake Workshop.</summary>
public sealed class FakeItem
{
    public ulong Id { get; init; }

    public string Title { get; set; } = "";

    public string Description { get; set; } = "";

    public string[] Tags { get; set; } = ["Building"];

    public ulong AuthorId { get; set; } = 76561198165729857;

    public string AuthorName { get; set; } = "Novak";

    public DateTimeOffset Updated { get; set; } = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    public long Subscriptions { get; set; } = 1000;

    public ulong[] Requires { get; set; } = [];

    public string[] Dlc { get; set; } = [];

    /// <summary>SteamCMD refuses to download the item anonymously.</summary>
    public bool AccessDenied { get; set; }

    /// <summary><c>$ITEM_TYPE</c> written into the downloaded mod.</summary>
    public string ItemType { get; set; } = "WORKSHOP_ITEMTYPE_BUILDING";
}

/// <summary>
/// An in-memory Steam: answers the Web API and Workshop page requests the manager makes, in the
/// shapes recorded from the real service, and stands in for SteamCMD.
/// </summary>
public sealed class FakeSteam : HttpMessageHandler
{
    private readonly Dictionary<ulong, FakeItem> _items = [];
    private readonly Dictionary<ulong, ulong[]> _collections = [];

    /// <summary>When true every request fails as if the network were down.</summary>
    public bool Offline { get; set; }

    /// <summary>Every URL requested so far.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>The argument lists SteamCMD was started with.</summary>
    public List<string[]> SteamCmdRuns { get; } = [];

    public IReadOnlyCollection<FakeItem> Items => _items.Values;

    public FakeItem Add(ulong id, string title, params string[] tags)
    {
        var item = new FakeItem { Id = id, Title = title, Tags = tags.Length == 0 ? ["Building"] : tags };
        _items[id] = item;
        return item;
    }

    public FakeItem this[ulong id] => _items[id];

    public void AddCollection(ulong id, params ulong[] children) => _collections[id] = children;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var url = request.RequestUri!.ToString();
        lock (Requests)
        {
            Requests.Add(url);
        }

        if (Offline)
        {
            throw new HttpRequestException("No such host is known.");
        }

        var path = request.RequestUri.AbsolutePath;
        var form = request.Content is null
            ? []
            : HttpUtility.ParseQueryString(await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var query = HttpUtility.ParseQueryString(request.RequestUri.Query);

        if (path.Contains("GetPublishedFileDetails", StringComparison.Ordinal))
        {
            var ids = Enumerable.Range(0, int.Parse(form["itemcount"] ?? "0")).Select(i => ulong.Parse(form[$"publishedfileids[{i}]"]!)).ToList();
            return Json(new { response = new { result = 1, resultcount = ids.Count, publishedfiledetails = ids.Select(Details).ToList() } });
        }

        if (path.Contains("GetCollectionDetails", StringComparison.Ordinal))
        {
            var id = ulong.Parse(form["publishedfileids[0]"]!);
            object detail = _collections.TryGetValue(id, out var children)
                ? new { publishedfileid = id.ToString(), result = 1, children = children.Select((c, i) => new { publishedfileid = c.ToString(), sortorder = i + 1, filetype = 0 }).ToList() }
                : new { publishedfileid = id.ToString(), result = 9 };
            return Json(new { response = new { result = 1, resultcount = 1, collectiondetails = new[] { detail } } });
        }

        if (path.Contains("/workshop/browse", StringComparison.Ordinal))
        {
            return Html(BrowsePage(query));
        }

        if (path.Contains("/sharedfiles/filedetails", StringComparison.Ordinal))
        {
            return ulong.TryParse(query["id"], out var id) && _items.TryGetValue(id, out var item)
                ? Html(ItemPage(item))
                : Html("<html><body><div class=\"error_ctn\">That item does not exist.</div></body></html>");
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    /// <summary>Stands in for the SteamCMD process: writes the requested items and prints SteamCMD's messages.</summary>
    public Task<int> RunSteamCmdAsync(ProcessStartInfo start, Action<string> onLine, CancellationToken cancellationToken)
    {
        var args = start.ArgumentList.ToArray();
        SteamCmdRuns.Add(args);
        var root = args[Array.IndexOf(args, "+force_install_dir") + 1];
        onLine("Steam Console Client (c) Valve Corporation - version 1700000000");
        onLine("Connecting anonymously to Steam Public...OK");

        if (Offline)
        {
            onLine("FAILED (No Connection) login");
            return Task.FromResult(5);
        }

        for (var i = 0; i < args.Length - 2; i++)
        {
            if (args[i] != "+workshop_download_item")
            {
                continue;
            }

            var id = ulong.Parse(args[i + 2]);
            if (!_items.TryGetValue(id, out var item))
            {
                onLine($"ERROR! Download item {id} failed (File Not Found).");
            }
            else if (item.AccessDenied)
            {
                onLine($"ERROR! Download item {id} failed (Access Denied).");
            }
            else
            {
                var folder = Path.Combine(root, "steamapps", "workshop", "content", args[i + 1], id.ToString());
                GameFixture.WriteMod(folder, id, item.Title, item.ItemType, item.AuthorId);
                GameFixture.Write(Path.Combine(folder, "version.txt"), item.Updated.ToUnixTimeSeconds().ToString());
                onLine($"Success. Downloaded item {id} to \"{folder}\" (4096 bytes) ");
            }
        }

        return Task.FromResult(0);
    }

    private object Details(ulong id)
    {
        if (!_items.TryGetValue(id, out var item))
        {
            return new { publishedfileid = id.ToString(), result = 9 };
        }

        return new
        {
            publishedfileid = id.ToString(),
            result = 1,
            creator = item.AuthorId.ToString(),
            creator_app_id = 784150,
            consumer_app_id = 784150,
            filename = "",
            file_size = "4096",
            preview_url = $"https://images.steamusercontent.com/ugc/{id}/preview/",
            title = item.Title,
            description = item.Description,
            time_created = item.Updated.AddDays(-30).ToUnixTimeSeconds(),
            time_updated = item.Updated.ToUnixTimeSeconds(),
            visibility = 0,
            subscriptions = item.Subscriptions,
            favorited = item.Subscriptions / 10,
            views = item.Subscriptions * 3,
            tags = item.Tags.Select(t => new { tag = t }).ToList(),
        };
    }

    private string BrowsePage(System.Collections.Specialized.NameValueCollection query)
    {
        var text = (query["searchtext"] ?? "").Trim();
        var tags = query.GetValues("requiredtags[]") ?? [];
        var page = int.TryParse(query["p"], out var p) ? Math.Max(1, p) : 1;
        var size = int.TryParse(query["numperpage"], out var n) ? n : 30;

        IEnumerable<FakeItem> matches = _items.Values
            .Where(i => text.Length == 0 || text.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(w => (i.Title + " " + i.Description).Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Where(i => tags.All(t => i.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)));

        matches = query["browsesort"] switch
        {
            "lastupdated" or "mostrecent" => matches.OrderByDescending(i => i.Updated),
            _ => matches.OrderByDescending(i => i.Subscriptions),
        };

        var all = matches.ToList();
        var shown = all.Skip((page - 1) * size).Take(size).ToList();

        var data = new
        {
            eresult = 1,
            current_page = page,
            total_pages = (int)Math.Ceiling(all.Count / (double)size),
            total_count = all.Count,
            results = shown.Select(i => new
            {
                publishedfileid = i.Id.ToString(),
                creator = i.AuthorId.ToString(),
                consumer_appid = 784150,
                preview_url = $"https://images.steamusercontent.com/ugc/{i.Id}/preview/",
                title = i.Title,
                short_description = i.Description,
                time_created = i.Updated.AddDays(-30).ToUnixTimeSeconds(),
                time_updated = i.Updated.ToUnixTimeSeconds(),
                file_size = "4096",
                tags = i.Tags.Select(t => new { tag = t, display_name = t }).ToList(),
                subscriptions = i.Subscriptions,
                favorited = i.Subscriptions / 10,
                views = i.Subscriptions * 3,
                star_rating = 4,
                total_votes = 120,
                num_children = i.Requires.Length,
                children = Array.Empty<object>(),
            }).ToList(),
            next_cursor = "AoJ4",
            creator_player_link_details = shown
                .GroupBy(i => i.AuthorId)
                .Select(g => new { public_data = new { steamid = g.Key.ToString(), persona_name = g.First().AuthorName } })
                .ToList(),
        };

        var queryData = new
        {
            mutations = Array.Empty<object>(),
            queries = new object[]
            {
                new { state = new { data = new { country = "US" }, status = "success" }, queryKey = new object[] { "UserConfig" } },
                new { state = new { data, status = "success" }, queryKey = new object[] { "workshop_browse", 784150, new { page, sort = query["browsesort"] } } },
            },
        };

        // The real page embeds the data cache as a JSON string inside a JSON document.
        var ssr = JsonSerializer.Serialize(new { renderContext = new { queryData = JsonSerializer.Serialize(queryData), locale = "english" } });
        return "<!DOCTYPE html><html><head><title>Steam Workshop</title></head><body><div id=\"application_root\"></div>"
               + "<script type=\"application/json\" id=\"valve-ssr-data\" nonce=\"abc123\">" + ssr + "</script></body></html>";
    }

    private string ItemPage(FakeItem item)
    {
        var html = new StringBuilder("<!DOCTYPE html><html><body><div class=\"workshopItemTitle\">")
            .Append(WebUtility.HtmlEncode(item.Title)).Append("</div>")
            .Append("<div class=\"creatorsBlock\">\n\t<div class=\"friendBlock persona offline\" data-miniprofile=\"1\">\n\t\t<a class=\"friendBlockLinkOverlay\" href=\"https://steamcommunity.com/id/x\"></a>")
            .Append("\n\t\t<div class=\"playerAvatar offline\"><img src=\"a.jpg\"></div>\n\t\t<div class=\"friendBlockContent\">\n\t\t\t\t")
            .Append(WebUtility.HtmlEncode(item.AuthorName)).Append("<br>\n\t\t\t<span class=\"friendSmallText\">Offline</span></div></div></div>");

        if (item.Dlc.Length > 0)
        {
            html.Append("<div class=\"requiredDLCContainer\">");
            foreach (var dlc in item.Dlc)
            {
                html.Append("<div class=\"requiredDLCItem\"><span class=\"requiredDLCName\"><a href=\"https://store.steampowered.com/app/2499360\">")
                    .Append(WebUtility.HtmlEncode("Workers & Resources: Soviet Republic - " + dlc)).Append("</a></span></div>");
            }

            html.Append("</div>");
        }

        if (item.Requires.Length > 0)
        {
            html.Append("<div class=\"requiredItemsContainer\" id=\"RequiredItems\">");
            foreach (var required in item.Requires)
            {
                var title = _items.TryGetValue(required, out var r) ? r.Title : "Unknown";
                html.Append("<a href=\"https://steamcommunity.com/workshop/filedetails/?id=").Append(required)
                    .Append("\" target=\"_blank\"><div class=\"requiredItem\">").Append(WebUtility.HtmlEncode(title)).Append("</div></a>");
            }

            html.Append("</div>");
        }

        // Links elsewhere on the page must not be mistaken for requirements.
        html.Append("<div class=\"rightSectionTopTitle\">Popular Discussions</div>")
            .Append("<a href=\"https://steamcommunity.com/sharedfiles/filedetails/?id=999999\">More from this author</a></body></html>");
        return html.ToString();
    }

    private static HttpResponseMessage Json(object body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Html(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/html") };
}
