using CommunityToolkit.Mvvm.ComponentModel;
using Wrsr.ModManager.Core.Search;

namespace Wrsr.ModManager.ViewModels;

/// <summary>One selectable filter value with its result count, e.g. "Vehicle (42)".</summary>
public sealed partial class FacetValueViewModel : ObservableObject
{
    private readonly Action<FacetValueViewModel> _toggled;
    private bool _ready;

    /// <summary>Creates a facet value.</summary>
    public FacetValueViewModel(string field, FacetValue value, Action<FacetValueViewModel> toggled)
    {
        Field = field;
        Value = value.Value;
        Label = value.Label;
        Count = value.Count;
        IsSelected = value.Selected;
        _toggled = toggled;
        _ready = true;
    }

    /// <summary>Query field the value belongs to, e.g. <c>type</c>.</summary>
    public string Field { get; }

    /// <summary>The value as written in a query.</summary>
    public string Value { get; }

    /// <summary>The value as shown to users.</summary>
    public string Label { get; }

    /// <summary>Number of results with this value.</summary>
    public int Count { get; }

    /// <summary>Label and count together.</summary>
    public string Display => $"{Label} ({Count:N0})";

    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"{Label}, {Count} results";

    /// <summary>Whether the query filters on this value. Changing it edits the query.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (_ready)
        {
            _toggled(this);
        }
    }

    /// <summary>Sets the selection without editing the query (used when the list is rebuilt).</summary>
    internal void SetSilently(bool selected)
    {
        _ready = false;
        IsSelected = selected;
        _ready = true;
    }
}

/// <summary>A titled group of filter values, e.g. "Type".</summary>
/// <param name="Field">Query field, e.g. <c>type</c>.</param>
/// <param name="Title">Heading.</param>
/// <param name="Values">The values, most useful first.</param>
public sealed record FacetGroupViewModel(string Field, string Title, IReadOnlyList<FacetValueViewModel> Values);

/// <summary>A sort order offered in the sort menu.</summary>
/// <param name="Key">The sort key.</param>
/// <param name="Label">Text shown in the menu.</param>
public sealed record SortOption(SortKey Key, string Label)
{
    /// <summary>The sort orders that make sense for installed mods.</summary>
    public static IReadOnlyList<SortOption> ForLibrary { get; } =
    [
        new(SortKey.Relevance, "Best match"), new(SortKey.Name, "Name"), new(SortKey.Updated, "Recently updated"),
        new(SortKey.Size, "Largest"), new(SortKey.Subscriptions, "Most subscribed"),
    ];

    /// <summary>The sort orders the Workshop can apply.</summary>
    public static IReadOnlyList<SortOption> ForWorkshop { get; } =
    [
        new(SortKey.Relevance, "Best match / most popular"), new(SortKey.Updated, "Recently updated"),
        new(SortKey.Created, "Newest"), new(SortKey.Subscriptions, "Most subscribed"),
    ];
}
