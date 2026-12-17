using System.Text.Json;
using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>
/// Client for the Steam Web API. Item details and collection contents need no key;
/// catalogue queries (<see cref="QueryAsync"/>) need the user's free Web API key.
/// </summary>
public sealed class SteamWebApiClient
{
    private const string Host = "https://api.steampowered.com";
    private const int BatchSize = 100;

    private readonly HttpClient _http;

    /// <summary>Creates a client using the given HTTP client.</summary>
    public SteamWebApiClient(HttpClient http) => _http = http;

    /// <summary>
    /// Fetches details for the given items. Items that do not exist, are hidden, or belong to
    /// another game are simply absent from the result. Required items are not included in this
    /// answer (Steam only returns them from keyed queries and on the item's page).
    /// </summary>
    public async Task<IReadOnlyList<WorkshopItem>> GetDetailsAsync(IEnumerable<ulong> ids, CancellationToken cancellationToken = default)
    {
        var all = ids.Where(i => i != 0).Distinct().ToList();
        var items = new List<WorkshopItem>();

        foreach (var batch in all.Chunk(BatchSize))
        {
            var form = new List<KeyValuePair<string, string>> { new("itemcount", batch.Length.ToString()) };
            form.AddRange(batch.Select((id, index) => new KeyValuePair<string, string>($"publishedfileids[{index}]", id.ToString())));

            using var document = await PostAsync($"{Host}/ISteamRemoteStorage/GetPublishedFileDetails/v1/", form, cancellationToken).ConfigureAwait(false);
            if (document.RootElement.TryGetProperty("response", out var response))
            {
                items.AddRange(SteamJson.Array(response, "publishedfiledetails")
                    .Select(e => SteamJson.ParseItem(e))
                    .Where(i => i is not null)
                    .Select(i => i!));
            }
        }

        return items;
    }

    /// <summary>
    /// The items contained in a Workshop collection, in the collection's order.
    /// Returns an empty list when the id is not a collection.
    /// </summary>
    public async Task<IReadOnlyList<ulong>> GetCollectionAsync(ulong collectionId, CancellationToken cancellationToken = default)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("collectioncount", "1"),
            new("publishedfileids[0]", collectionId.ToString()),
        };

        using var document = await PostAsync($"{Host}/ISteamRemoteStorage/GetCollectionDetails/v1/", form, cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("response", out var response))
        {
            return [];
        }

        return SteamJson.Array(response, "collectiondetails")
            .SelectMany(c => SteamJson.Array(c, "children"))
            .Select(c => SteamJson.UInt64(c, "publishedfileid"))
            .Where(id => id != 0)
            .Distinct()
            .ToList();
    }

    /// <summary>Searches the catalogue through <c>IPublishedFileService/QueryFiles</c>. Requires a Web API key.</summary>
    public async Task<WorkshopPage> QueryAsync(WorkshopQuery query, string apiKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);

        // EPublishedFileQueryType values.
        var queryType = query.Sort switch
        {
            WorkshopSort.Trending => 3,
            WorkshopSort.MostRecent => 1,
            WorkshopSort.LastUpdated => 21,
            WorkshopSort.MostSubscribed => 9,
            _ => string.IsNullOrWhiteSpace(query.Text) ? 9 : 12,
        };

        var parameters = new List<string>
        {
            "key=" + Uri.EscapeDataString(apiKey),
            "appid=" + GameIds.SteamAppId,
            "query_type=" + queryType,
            "page=" + Math.Max(1, query.Page),
            "numperpage=" + Math.Clamp(query.PageSize, 1, 100),
            "return_tags=true",
            "return_children=true",
            "return_vote_data=true",
            "return_metadata=true",
        };

        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            parameters.Add("search_text=" + Uri.EscapeDataString(query.Text));
        }

        if (query.Sort == WorkshopSort.Trending)
        {
            parameters.Add("days=7");
        }

        parameters.AddRange(query.RequiredTags.Select((tag, index) => $"requiredtags[{index}]=" + Uri.EscapeDataString(tag)));

        using var document = await GetAsync($"{Host}/IPublishedFileService/QueryFiles/v1/?{string.Join('&', parameters)}", cancellationToken).ConfigureAwait(false);
        if (!document.RootElement.TryGetProperty("response", out var response))
        {
            return WorkshopPage.Empty;
        }

        var items = SteamJson.Array(response, "publishedfiledetails")
            .Select(e => SteamJson.ParseItem(e))
            .Where(i => i is not null)
            .Select(i => i!)
            .ToList();

        var names = await GetPlayerNamesAsync(items.Select(i => i.AuthorId), apiKey, cancellationToken).ConfigureAwait(false);
        var named = items.Select(i => names.TryGetValue(i.AuthorId, out var name) ? WithAuthor(i, name) : i).ToList();

        var total = (int)SteamJson.Int64(response, "total");
        var pageSize = Math.Clamp(query.PageSize, 1, 100);
        return new WorkshopPage(named, total, Math.Max(1, query.Page), (total + pageSize - 1) / pageSize);
    }

    /// <summary>Looks up display names for Steam accounts. Requires a Web API key; failures yield an empty map.</summary>
    public async Task<IReadOnlyDictionary<ulong, string>> GetPlayerNamesAsync(IEnumerable<ulong> steamIds, string apiKey, CancellationToken cancellationToken = default)
    {
        var names = new Dictionary<ulong, string>();
        try
        {
            foreach (var batch in steamIds.Where(i => i != 0).Distinct().Chunk(BatchSize))
            {
                var url = $"{Host}/ISteamUser/GetPlayerSummaries/v2/?key={Uri.EscapeDataString(apiKey)}&steamids={string.Join(',', batch)}";
                using var document = await GetAsync(url, cancellationToken).ConfigureAwait(false);
                if (document.RootElement.TryGetProperty("response", out var response))
                {
                    foreach (var player in SteamJson.Array(response, "players"))
                    {
                        names[SteamJson.UInt64(player, "steamid")] = SteamJson.String(player, "personaname");
                    }
                }
            }
        }
        catch (WorkshopException)
        {
            // Author names are a nicety; results are still useful without them.
        }

        return names;
    }

    internal static WorkshopItem WithAuthor(WorkshopItem item, string authorName) =>
        new(item.Id, item.Title, item.Description, item.Category, item.Tags, item.AuthorId, authorName, item.PreviewUrl,
            item.FileSizeBytes, item.Subscriptions, item.Favorites, item.Views, item.Score, item.CreatedUtc, item.UpdatedUtc,
            item.RequiredItems, item.RequiredDlc);

    private async Task<JsonDocument> PostAsync(string url, IEnumerable<KeyValuePair<string, string>> form, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await _http.PostAsync(url, content, cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new WorkshopException("Steam could not be reached. Check your internet connection.", ex);
        }
    }

    private async Task<JsonDocument> GetAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
            return await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new WorkshopException("Steam could not be reached. Check your internet connection.", ex);
        }
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if ((int)response.StatusCode is 401 or 403)
        {
            throw new WorkshopException("Steam rejected the Web API key. Check the key in Settings.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new WorkshopException($"Steam answered with an error ({(int)response.StatusCode}). Try again in a moment.");
        }

        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new WorkshopException("Steam sent an answer that could not be read.", ex);
        }
    }
}
