using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>
/// Reads the public Steam Workshop web pages, for users without a Web API key.
///
/// The browse page embeds its results as JSON (the data the page itself renders from), which is
/// read directly. Should that block ever disappear, the reader falls back to collecting the item
/// ids linked on the page and asking the key-less details API about them. The item page is only
/// used for what no key-less API reports: required items and required DLC.
/// </summary>
public sealed partial class WorkshopPageReader
{
    private const string BrowseUrl = "https://steamcommunity.com/workshop/browse/";
    private const string ItemUrl = "https://steamcommunity.com/sharedfiles/filedetails/";
    private const string DlcPrefix = "Workers & Resources: Soviet Republic - ";

    private readonly HttpClient _http;
    private readonly SteamWebApiClient _api;

    /// <summary>Creates a reader using the given HTTP client.</summary>
    public WorkshopPageReader(HttpClient http)
    {
        _http = http;
        _api = new SteamWebApiClient(http);
    }

    /// <summary>The address of an item's Workshop page.</summary>
    public static string ItemPageUrl(ulong id) => $"{ItemUrl}?id={id}";

    /// <summary>Fetches one page of the catalogue.</summary>
    public async Task<WorkshopPage> BrowseAsync(WorkshopQuery query, CancellationToken cancellationToken = default)
    {
        var html = await GetStringAsync(BuildBrowseUrl(query), cancellationToken).ConfigureAwait(false);
        var page = ParseBrowsePage(html, query);
        if (page is not null)
        {
            return page;
        }

        // Fallback: ids only, then details from the API.
        var ids = ExtractItemIds(html);
        var items = await _api.GetDetailsAsync(ids, cancellationToken).ConfigureAwait(false);
        var ordered = ids.Select(id => items.FirstOrDefault(i => i.Id == id)).Where(i => i is not null).Select(i => i!).ToList();
        var hasMore = ids.Count >= Math.Min(query.PageSize, 30);
        return new WorkshopPage(ordered, ordered.Count + (hasMore ? 1 : 0), Math.Max(1, query.Page), Math.Max(1, query.Page) + (hasMore ? 1 : 0));
    }

    /// <summary>Reads an item's required items and required DLC from its Workshop page.</summary>
    public async Task<WorkshopRequirements> GetRequirementsAsync(ulong id, CancellationToken cancellationToken = default)
    {
        var html = await GetStringAsync(ItemPageUrl(id), cancellationToken).ConfigureAwait(false);
        return ParseRequirements(html);
    }

    internal static string BuildBrowseUrl(WorkshopQuery query)
    {
        var hasText = !string.IsNullOrWhiteSpace(query.Text);
        var sort = query.Sort switch
        {
            WorkshopSort.Trending => "trend",
            WorkshopSort.MostRecent => "mostrecent",
            WorkshopSort.LastUpdated => "lastupdated",
            WorkshopSort.MostSubscribed => "totaluniquesubscribers",
            _ => hasText ? "textsearch" : "totaluniquesubscribers",
        };

        var parts = new List<string>
        {
            "appid=" + GameIds.SteamAppId,
            "section=readytouseitems",
            "browsesort=" + sort,
            "actualsort=" + sort,
            "p=" + Math.Max(1, query.Page),
            "numperpage=" + Math.Clamp(query.PageSize, 1, 30),
            "l=english",
        };

        if (hasText)
        {
            parts.Add("searchtext=" + Uri.EscapeDataString(query.Text.Trim()));
        }

        if (query.Sort == WorkshopSort.Trending)
        {
            parts.Add("days=7");
        }

        parts.AddRange(query.RequiredTags.Select(tag => "requiredtags%5B%5D=" + Uri.EscapeDataString(tag)));
        return BrowseUrl + "?" + string.Join('&', parts);
    }

    /// <summary>
    /// Reads the results embedded in a browse page. Returns null when the page does not carry
    /// the expected data block, so the caller can fall back.
    /// </summary>
    internal static WorkshopPage? ParseBrowsePage(string html, WorkshopQuery query)
    {
        try
        {
            var open = SsrScriptTag().Match(html);
            if (!open.Success)
            {
                return null;
            }

            var start = open.Index + open.Length;
            var end = html.IndexOf("</script>", start, StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                return null;
            }

            using var outer = JsonDocument.Parse(html[start..end]);
            if (!outer.RootElement.TryGetProperty("renderContext", out var context)
                || !context.TryGetProperty("queryData", out var queryData)
                || queryData.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            // The page's own data cache, serialised as a JSON string inside the JSON.
            using var inner = JsonDocument.Parse(queryData.GetString()!);
            JsonElement? browse = null;
            var names = new Dictionary<ulong, string>();

            foreach (var entry in SteamJson.Array(inner.RootElement, "queries"))
            {
                if (!entry.TryGetProperty("queryKey", out var key) || key.ValueKind != JsonValueKind.Array || key.GetArrayLength() == 0)
                {
                    continue;
                }

                var kind = key[0].ValueKind == JsonValueKind.String ? key[0].GetString() : "";
                if (!entry.TryGetProperty("state", out var state) || !state.TryGetProperty("data", out var data))
                {
                    continue;
                }

                if (kind == "workshop_browse" && data.ValueKind == JsonValueKind.Object)
                {
                    browse = data;
                }
                else if (kind == "PlayerLinkDetails")
                {
                    AddName(names, data);
                }
            }

            if (browse is not { } result)
            {
                return null;
            }

            foreach (var player in SteamJson.Array(result, "creator_player_link_details"))
            {
                AddName(names, player);
            }

            var items = SteamJson.Array(result, "results")
                .Select(e => SteamJson.ParseItem(e, names))
                .Where(i => i is not null)
                .Select(i => i!)
                .ToList();

            var total = (int)SteamJson.Int64(result, "total_count");
            var pages = (int)SteamJson.Int64(result, "total_pages");
            var current = (int)SteamJson.Int64(result, "current_page");
            return new WorkshopPage(items, Math.Max(total, items.Count), current > 0 ? current : Math.Max(1, query.Page), pages);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The distinct item ids linked on a page, in order of first appearance.</summary>
    internal static IReadOnlyList<ulong> ExtractItemIds(string html) =>
        ItemLink().Matches(html)
            .Select(m => ulong.TryParse(m.Groups[1].Value, out var id) ? id : 0UL)
            .Where(id => id != 0)
            .Distinct()
            .ToList();

    /// <summary>Reads the "Required items" and "Required DLC" boxes of an item page.</summary>
    internal static WorkshopRequirements ParseRequirements(string html)
    {
        var items = new List<ulong>();
        var marker = html.IndexOf("id=\"RequiredItems\"", StringComparison.Ordinal);
        if (marker >= 0)
        {
            // The box ends where the next sidebar section begins.
            var end = html.IndexOf("rightSectionTopTitle", marker, StringComparison.Ordinal);
            var section = end > marker ? html[marker..end] : html[marker..Math.Min(html.Length, marker + 50_000)];
            items.AddRange(ExtractItemIds(section));
        }

        var dlc = DlcName().Matches(html)
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim())
            .Select(name => name.StartsWith(DlcPrefix, StringComparison.OrdinalIgnoreCase) ? name[DlcPrefix.Length..] : name)
            .Where(name => name.Length > 0)
            .Distinct()
            .ToList();

        var author = AuthorName().Match(html);
        return new WorkshopRequirements(items, dlc, author.Success ? WebUtility.HtmlDecode(author.Groups[1].Value).Trim() : "");
    }

    private static void AddName(Dictionary<ulong, string> names, JsonElement playerLink)
    {
        if (playerLink.ValueKind == JsonValueKind.Object && playerLink.TryGetProperty("public_data", out var data))
        {
            var id = SteamJson.UInt64(data, "steamid");
            var name = SteamJson.String(data, "persona_name");
            if (id != 0 && name.Length > 0)
            {
                names[id] = name;
            }
        }
    }

    private async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new WorkshopException($"The Steam Workshop answered with an error ({(int)response.StatusCode}). Try again in a moment.");
            }

            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new WorkshopException("The Steam Workshop could not be reached. Check your internet connection.", ex);
        }
    }

    [GeneratedRegex("<script[^>]*id=\"valve-ssr-data\"[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex SsrScriptTag();

    [GeneratedRegex(@"filedetails/\?id=(\d+)")]
    private static partial Regex ItemLink();

    [GeneratedRegex("class=\"creatorsBlock\".*?class=\"friendBlockContent\">\\s*([^<]+?)\\s*<", RegexOptions.Singleline)]
    private static partial Regex AuthorName();

    [GeneratedRegex("class=\"requiredDLCName\">\\s*<a[^>]*>([^<]+)</a>")]
    private static partial Regex DlcName();
}
