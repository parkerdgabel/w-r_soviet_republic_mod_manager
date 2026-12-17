using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>Orderings the Steam Workshop offers.</summary>
public enum WorkshopSort
{
    /// <summary>Best text match (falls back to most subscribed when there is no search text).</summary>
    Relevance,

    /// <summary>Most popular over the last week.</summary>
    Trending,

    /// <summary>Most recently published.</summary>
    MostRecent,

    /// <summary>Most recently updated.</summary>
    LastUpdated,

    /// <summary>Most subscribed of all time.</summary>
    MostSubscribed,
}

/// <summary>A request for one page of the Workshop catalogue.</summary>
public sealed record WorkshopQuery
{
    /// <summary>Free text to search for; empty to browse.</summary>
    public string Text { get; init; } = "";

    /// <summary>Tags an item must have all of.</summary>
    public IReadOnlyList<string> RequiredTags { get; init; } = [];

    /// <summary>Ordering.</summary>
    public WorkshopSort Sort { get; init; } = WorkshopSort.Relevance;

    /// <summary>Page number, starting at 1.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Items per page (Steam allows at most 30 on its public pages).</summary>
    public int PageSize { get; init; } = 30;
}

/// <summary>One page of Workshop results.</summary>
/// <param name="Items">The items on this page, in Steam's order.</param>
/// <param name="Total">Number of items matching the query across all pages.</param>
/// <param name="Page">This page's number, starting at 1.</param>
/// <param name="PageCount">Number of pages available.</param>
public sealed record WorkshopPage(IReadOnlyList<WorkshopItem> Items, int Total, int Page, int PageCount)
{
    /// <summary>A page with no results.</summary>
    public static WorkshopPage Empty { get; } = new([], 0, 1, 0);
}

/// <summary>What only an item's Workshop page tells: its requirements and its author's name.</summary>
/// <param name="Items">Ids of other Workshop items it requires.</param>
/// <param name="Dlc">Names of DLC it requires.</param>
/// <param name="AuthorName">The author's display name, or an empty string when the page does not show one.</param>
public sealed record WorkshopRequirements(IReadOnlyList<ulong> Items, IReadOnlyList<string> Dlc, string AuthorName = "");

/// <summary>Raised when Steam cannot be reached or answers in a way that cannot be understood.</summary>
public sealed class WorkshopException : Exception
{
    /// <summary>Creates the exception.</summary>
    public WorkshopException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
