using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>
/// Turns a parsed search query into the request Steam can answer. Steam handles free text,
/// required tags (which is also how categories are expressed) and ordering; every other filter
/// is applied afterwards to the page Steam returns.
/// </summary>
public static class QueryTranslator
{
    /// <summary>Builds the Workshop request for a query and page.</summary>
    public static WorkshopQuery Translate(SearchQuery query, int page, int pageSize = 30)
    {
        // Positive words and phrases become Steam's search text; exclusions are applied locally.
        var text = string.Join(' ', query.Terms
            .Where(t => !t.Negated)
            .Select(t => t.IsPhrase ? "\"" + string.Join(' ', t.Tokens) + "\"" : t.Tokens[0]));

        var tags = new List<string>();
        foreach (var clause in query.Filters.Where(f => !f.Negated))
        {
            switch (clause.Filter)
            {
                // Steam can only require all tags, so an either/or list is left to the local filter.
                case QueryFilter.Category { Item.Length: 1 } category when ModCategoryModule.SteamTag(category.Item[0]).Length > 0:
                    tags.Add(ModCategoryModule.SteamTag(category.Item[0]));
                    break;

                case QueryFilter.Tag { Item.Length: 1 } tag:
                    var official = OfficialTag(tag.Item[0]);
                    if (official is not null)
                    {
                        tags.Add(official);
                    }

                    break;
            }
        }

        var sort = query.Sort switch
        {
            SortKey.Updated => WorkshopSort.LastUpdated,
            SortKey.Created => WorkshopSort.MostRecent,
            SortKey.Subscriptions => WorkshopSort.MostSubscribed,
            _ => WorkshopSort.Relevance,
        };

        return new WorkshopQuery
        {
            Text = text,
            RequiredTags = tags.Distinct().ToList(),
            Sort = sort,
            Page = Math.Max(1, page),
            PageSize = pageSize,
        };
    }

    /// <summary>The exact Workshop tag a folded filter value names, or null when it names none.</summary>
    private static string? OfficialTag(string folded) =>
        WorkshopTags.VehicleKinds.Concat(WorkshopTags.BuildingKinds).FirstOrDefault(t => Text.Fold(t) == folded);
}
