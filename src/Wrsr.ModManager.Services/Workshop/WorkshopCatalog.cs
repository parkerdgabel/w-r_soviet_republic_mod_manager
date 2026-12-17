using System.Text.Json;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Settings;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>
/// The Workshop as the rest of the application sees it: browse, look up items, resolve
/// requirements. It picks the data source (Web API with a key, public pages without) and keeps
/// a cache on disk so items seen once stay available offline.
/// </summary>
public sealed class WorkshopCatalog
{
    private sealed class CacheEntry
    {
        public WorkshopItem? Item { get; set; }

        public DateTimeOffset FetchedUtc { get; set; }

        public bool RequirementsKnown { get; set; }
    }

    private readonly SteamWebApiClient _api;
    private readonly WorkshopPageReader _pages;
    private readonly string _cacheFile;
    private readonly Func<string> _apiKey;
    private readonly Lock _gate = new();
    private Dictionary<ulong, CacheEntry> _cache = [];
    private bool _dirty;

    /// <summary>Creates a catalogue.</summary>
    /// <param name="http">HTTP client used for all requests.</param>
    /// <param name="cacheFolder">Folder for the metadata cache.</param>
    /// <param name="apiKey">Returns the current Steam Web API key, or an empty string.</param>
    public WorkshopCatalog(HttpClient http, string cacheFolder, Func<string> apiKey)
    {
        _api = new SteamWebApiClient(http);
        _pages = new WorkshopPageReader(http);
        _cacheFile = Path.Combine(cacheFolder, "workshop.json");
        _apiKey = apiKey;
        Load();
    }

    /// <summary>True when a Web API key is configured, enabling the richer keyed queries.</summary>
    public bool HasApiKey => !string.IsNullOrWhiteSpace(_apiKey());

    /// <summary>Every item in the cache.</summary>
    public IReadOnlyList<WorkshopItem> CachedItems
    {
        get
        {
            lock (_gate)
            {
                return _cache.Values.Where(e => e.Item is not null).Select(e => e.Item!).ToList();
            }
        }
    }

    /// <summary>The cached copy of an item, or null.</summary>
    public WorkshopItem? TryGetCached(ulong id)
    {
        lock (_gate)
        {
            return _cache.TryGetValue(id, out var entry) ? entry.Item : null;
        }
    }

    /// <summary>Fetches one page of the catalogue and caches the items on it.</summary>
    public async Task<WorkshopPage> BrowseAsync(WorkshopQuery query, CancellationToken cancellationToken = default)
    {
        var key = _apiKey();
        var page = string.IsNullOrWhiteSpace(key)
            ? await _pages.BrowseAsync(query, cancellationToken).ConfigureAwait(false)
            : await _api.QueryAsync(query, key, cancellationToken).ConfigureAwait(false);

        // Keyed queries include required items; page results do not.
        var merged = page.Items.Select(item => Store(item, requirementsKnown: !string.IsNullOrWhiteSpace(key))).ToList();
        Save();
        return page with { Items = merged };
    }

    /// <summary>
    /// Returns details for the given items, using cached copies no older than
    /// <paramref name="maxAge"/> and fetching the rest. Unknown ids are omitted.
    /// </summary>
    public async Task<IReadOnlyList<WorkshopItem>> GetItemsAsync(IEnumerable<ulong> ids, TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        var wanted = ids.Where(i => i != 0).Distinct().ToList();
        var now = DateTimeOffset.UtcNow;
        List<ulong> stale;

        lock (_gate)
        {
            stale = wanted.Where(id => !_cache.TryGetValue(id, out var e) || e.Item is null || now - e.FetchedUtc > maxAge).ToList();
        }

        if (stale.Count > 0)
        {
            foreach (var item in await _api.GetDetailsAsync(stale, cancellationToken).ConfigureAwait(false))
            {
                Store(item, requirementsKnown: false);
            }

            Save();
        }

        lock (_gate)
        {
            return wanted.Where(id => _cache.TryGetValue(id, out var e) && e.Item is not null).Select(id => _cache[id].Item!).ToList();
        }
    }

    /// <summary>
    /// The item with its required items and DLC filled in. The requirements are read from the
    /// item's Workshop page the first time and cached afterwards. Returns null for unknown ids.
    /// </summary>
    public async Task<WorkshopItem?> GetWithRequirementsAsync(ulong id, CancellationToken cancellationToken = default)
    {
        var item = (await GetItemsAsync([id], TimeSpan.FromHours(1), cancellationToken).ConfigureAwait(false)).FirstOrDefault();
        if (item is null)
        {
            return null;
        }

        lock (_gate)
        {
            if (_cache[id].RequirementsKnown)
            {
                return _cache[id].Item;
            }
        }

        var requirements = await _pages.GetRequirementsAsync(id, cancellationToken).ConfigureAwait(false);
        var complete = new WorkshopItem(
            item.Id, item.Title, item.Description, item.Category, item.Tags, item.AuthorId,
            item.AuthorName.Length > 0 ? item.AuthorName : requirements.AuthorName, item.PreviewUrl,
            item.FileSizeBytes, item.Subscriptions, item.Favorites, item.Views, item.Score, item.CreatedUtc, item.UpdatedUtc,
            requirements.Items.ToArray(), requirements.Dlc.ToArray());

        lock (_gate)
        {
            _cache[id] = new CacheEntry { Item = complete, FetchedUtc = DateTimeOffset.UtcNow, RequirementsKnown = true };
            _dirty = true;
        }

        Save();
        return complete;
    }

    /// <summary>
    /// The given items plus everything they require, transitively, requirements first.
    /// Ids that do not exist on the Workshop are reported through <paramref name="unknown"/>.
    /// </summary>
    public async Task<IReadOnlyList<WorkshopItem>> ResolveWithRequirementsAsync(
        IEnumerable<ulong> ids,
        ICollection<ulong>? unknown = null,
        CancellationToken cancellationToken = default)
    {
        var resolved = new Dictionary<ulong, WorkshopItem>();
        var queue = new Queue<ulong>(ids.Distinct());
        var roots = queue.ToList();

        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (resolved.ContainsKey(id))
            {
                continue;
            }

            var item = await GetWithRequirementsAsync(id, cancellationToken).ConfigureAwait(false);
            if (item is null)
            {
                unknown?.Add(id);
                continue;
            }

            resolved[id] = item;
            foreach (var required in item.RequiredItems)
            {
                queue.Enqueue(required);
            }
        }

        return Analysis.DependencyClosure(resolved.Values, roots)
            .Where(resolved.ContainsKey)
            .Select(id => resolved[id])
            .ToList();
    }

    /// <summary>
    /// Expands collections: a collection id is replaced by the items it contains, anything else is
    /// kept as it is.
    /// </summary>
    public async Task<IReadOnlyList<ulong>> ExpandCollectionsAsync(IEnumerable<ulong> ids, CancellationToken cancellationToken = default)
    {
        var expanded = new List<ulong>();
        foreach (var id in ids.Distinct())
        {
            var children = await _api.GetCollectionAsync(id, cancellationToken).ConfigureAwait(false);
            if (children.Count > 0)
            {
                expanded.AddRange(children);
            }
            else
            {
                expanded.Add(id);
            }
        }

        return expanded.Distinct().ToList();
    }

    /// <summary>
    /// Extracts a Workshop item id from an id, or from a Workshop URL such as
    /// <c>https://steamcommunity.com/sharedfiles/filedetails/?id=123</c>. Returns false for anything else.
    /// </summary>
    public static bool TryParseItemReference(string text, out ulong id)
    {
        id = 0;
        var value = (text ?? "").Trim();
        if (ulong.TryParse(value, out id) && id != 0)
        {
            return true;
        }

        var marker = value.IndexOf("id=", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0 && value.Contains("steamcommunity.com", StringComparison.OrdinalIgnoreCase))
        {
            var digits = new string(value[(marker + 3)..].TakeWhile(char.IsDigit).ToArray());
            return ulong.TryParse(digits, out id) && id != 0;
        }

        return false;
    }

    /// <summary>Adds an item to the cache, keeping details the new copy lacks. Returns the merged item.</summary>
    private WorkshopItem Store(WorkshopItem item, bool requirementsKnown)
    {
        lock (_gate)
        {
            var merged = item;
            var known = requirementsKnown;

            if (_cache.TryGetValue(item.Id, out var existing) && existing.Item is { } old)
            {
                // Different sources omit different fields; never overwrite a known value with a blank.
                var keepRequirements = !requirementsKnown && existing.RequirementsKnown;
                merged = new WorkshopItem(
                    item.Id,
                    item.Title.Length > 0 ? item.Title : old.Title,
                    item.Description.Length >= old.Description.Length ? item.Description : old.Description,
                    item.Category != ModCategory.Unknown ? item.Category : old.Category,
                    item.Tags.Length > 0 ? item.Tags : old.Tags,
                    item.AuthorId != 0 ? item.AuthorId : old.AuthorId,
                    item.AuthorName.Length > 0 ? item.AuthorName : old.AuthorName,
                    item.PreviewUrl.Length > 0 ? item.PreviewUrl : old.PreviewUrl,
                    item.FileSizeBytes,
                    item.Subscriptions,
                    item.Favorites,
                    item.Views,
                    item.Score > 0 ? item.Score : old.Score,
                    item.CreatedUtc,
                    item.UpdatedUtc,
                    keepRequirements ? old.RequiredItems : item.RequiredItems,
                    item.RequiredDlc.Length > 0 ? item.RequiredDlc : old.RequiredDlc);

                // Requirements stay valid only for the version they were read from.
                known = requirementsKnown || (existing.RequirementsKnown && old.UpdatedUtc == item.UpdatedUtc);
            }

            _cache[item.Id] = new CacheEntry { Item = merged, FetchedUtc = DateTimeOffset.UtcNow, RequirementsKnown = known };
            _dirty = true;
            return merged;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_cacheFile))
            {
                var loaded = JsonSerializer.Deserialize<Dictionary<ulong, CacheEntry>>(File.ReadAllText(_cacheFile), JsonDefaults.Options);
                if (loaded is not null)
                {
                    _cache = loaded
                        .Where(kv => kv.Value?.Item is { Title: not null, Tags: not null, RequiredItems: not null, RequiredDlc: not null, Description: not null, AuthorName: not null, PreviewUrl: not null })
                        .ToDictionary(kv => kv.Key, kv => kv.Value);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            // A damaged cache is simply rebuilt.
            _cache = [];
        }
    }

    private void Save()
    {
        string json;
        lock (_gate)
        {
            if (!_dirty)
            {
                return;
            }

            json = JsonSerializer.Serialize(_cache, CompactOptions);
            _dirty = false;
        }

        try
        {
            AtomicFile.WriteAllText(_cacheFile, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The cache is an optimisation; failing to write it must not fail the operation.
        }
    }

    private static readonly JsonSerializerOptions CompactOptions = new(JsonDefaults.Options) { WriteIndented = false };
}
