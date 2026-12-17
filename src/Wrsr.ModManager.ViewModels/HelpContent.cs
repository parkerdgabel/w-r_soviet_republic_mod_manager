using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.ViewModels;

/// <summary>A search the Help page offers to try.</summary>
/// <param name="Query">The text to search for.</param>
/// <param name="Meaning">What it finds.</param>
public sealed record SearchExample(string Query, string Meaning);

/// <summary>
/// Reference content of the Help page that depends on how search behaves. It lives here, not in
/// the view, so tests can check every example against the real query parser.
/// </summary>
public static class HelpContent
{
    /// <summary>The search syntax by example.</summary>
    public static IReadOnlyList<SearchExample> SearchExamples { get; } =
    [
        new("tram depot", "Mods that mention both words, best matches first"),
        new("\"bus station\"", "The exact phrase"),
        new("tram -skin", "Mentions tram but not skin"),
        new("type:vehicle", "One kind of mod"),
        new("type:building,vehicle", "Either kind"),
        new("tag:tram", "A Workshop tag"),
        new("author:novak", "Mods by one author"),
        new("is:enabled", "Mods that are switched on (also is:disabled, is:installed)"),
        new("is:outdated", "Mods with a newer version on the Workshop"),
        new("is:missing-deps", "Mods whose required mods are missing or switched off"),
        new("is:plugin", "Mods that contain program code (DLL plugins)"),
        new("origin:steam", "Steam subscriptions (also managed, local, pack)"),
        new("size:>50mb", "Larger than 50 MB (also <, >=, <=)"),
        new("updated:30d", "Changed in the last 30 days (also 2w, 6m, 1y)"),
        new("updated:>1y", "Not changed for more than a year"),
        new("updated:>=2026-01", "Changed since January 2026"),
        new("subs:>10000", "More than 10,000 subscribers"),
        new("dlc:biomes", "Needs a paid DLC whose name contains this word"),
        new("type:vehicle sort:size", "Sorted; sort: takes relevance, name, updated, created, subs, size"),
    ];

    /// <summary>The values <c>type:</c> accepts, for display: "building, vehicle, …".</summary>
    public static string CategoryValues { get; } =
        string.Join(", ", ModCategoryModule.WorkshopCategories.Select(ModCategoryModule.Slug));
}
