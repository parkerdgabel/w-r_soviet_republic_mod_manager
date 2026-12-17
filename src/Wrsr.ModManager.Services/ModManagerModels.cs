using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;

namespace Wrsr.ModManager.Services;

/// <summary>A snapshot of everything the manager knows about the selected game copy.</summary>
/// <param name="Game">The selected game copy, or null when none is selected.</param>
/// <param name="Mods">Every mod found on disk, including loose-file packs.</param>
/// <param name="Deployed">What occupies the game's <c>workshop_wip</c> folder.</param>
/// <param name="InstalledVersions">Per Workshop item, the author's update time of the installed copy.</param>
/// <param name="Saves">Saved games and the mods they need.</param>
/// <param name="Issues">Detected problems, most serious first.</param>
/// <param name="Documents">One search document per installed mod.</param>
/// <param name="Index">Search index over <paramref name="Documents"/>.</param>
/// <param name="LocalSteamUser">SteamID64 of the local Steam user, or 0.</param>
public sealed record LibraryState(
    GameInstall? Game,
    IReadOnlyList<InstalledMod> Mods,
    IReadOnlyList<DeployedEntry> Deployed,
    IReadOnlyDictionary<ulong, DateTimeOffset> InstalledVersions,
    IReadOnlyList<SaveSummary> Saves,
    IReadOnlyList<Issue> Issues,
    IReadOnlyList<SearchDoc> Documents,
    SearchIndex Index,
    ulong LocalSteamUser)
{
    /// <summary>The state before anything has been scanned.</summary>
    public static LibraryState Empty { get; } = new(null, [], [], new Dictionary<ulong, DateTimeOffset>(), [], [], [], SearchIndex.Empty, 0);
}

/// <summary>What happened to one item during an install or update.</summary>
public enum InstallStatus
{
    /// <summary>Downloaded and added to the library.</summary>
    Installed,

    /// <summary>A newer version replaced the one in the library.</summary>
    Updated,

    /// <summary>Already in the library and current; nothing was downloaded.</summary>
    UpToDate,

    /// <summary>The item is a Steam subscription; Steam keeps it installed and current.</summary>
    ManagedBySteam,

    /// <summary>The id does not exist on the Workshop (or is hidden).</summary>
    NotFound,

    /// <summary>The download failed.</summary>
    Failed,
}

/// <summary>The outcome for one item of an install or update.</summary>
/// <param name="Id">The item.</param>
/// <param name="Title">Its title, when known.</param>
/// <param name="Status">What happened.</param>
/// <param name="Message">Details, phrased for the user.</param>
/// <param name="Requested">False when the item was pulled in as a requirement of another.</param>
public sealed record InstallResult(ulong Id, string Title, InstallStatus Status, string Message, bool Requested);

/// <summary>An installed mod for which the Workshop has a newer version.</summary>
/// <param name="Id">The item.</param>
/// <param name="Title">Its title.</param>
/// <param name="Origin">Who owns the installed files (Steam updates its own subscriptions).</param>
/// <param name="InstalledUtc">Update time of the installed version.</param>
/// <param name="AvailableUtc">Update time of the version on the Workshop.</param>
public sealed record UpdateInfo(ulong Id, string Title, ModOrigin Origin, DateTimeOffset InstalledUtc, DateTimeOffset AvailableUtc);

/// <summary>A page of Workshop search results.</summary>
/// <param name="Results">Hits, facets and highlighting for this page.</param>
/// <param name="Page">Page number, starting at 1.</param>
/// <param name="PageCount">Number of pages Steam reports.</param>
/// <param name="TotalOnSteam">Number of items Steam matched before local filters.</param>
/// <param name="Offline">True when Steam was unreachable and cached items were searched instead.</param>
/// <param name="Notice">A message to show above the results, or empty.</param>
public sealed record WorkshopSearchResults(SearchResults Results, int Page, int PageCount, int TotalOnSteam, bool Offline, string Notice);

/// <summary>An error with a message meant to be shown to the user as it is.</summary>
public sealed class ModManagerException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ModManagerException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
