using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Settings;

/// <summary>User preferences, stored as JSON in the data folder.</summary>
public sealed class AppSettings
{
    /// <summary>Folder of the game copy being managed; empty until one is chosen.</summary>
    public string GamePath { get; set; } = "";

    /// <summary>Store the chosen game copy came from.</summary>
    public StorePlatform Platform { get; set; } = StorePlatform.Standalone;

    /// <summary>Folder holding managed mods; empty means the default inside the data folder.</summary>
    public string LibraryPath { get; set; } = "";

    /// <summary>How enabled mods are placed into the game folder.</summary>
    public DeployMode DeployMode { get; set; } = DeployMode.Link;

    /// <summary>What to write into <c>$OWNER_ID</c> when deploying.</summary>
    public OwnerIdPolicy OwnerIdPolicy { get; set; } = OwnerIdPolicy.Keep;

    /// <summary>The owner id used with <see cref="OwnerIdPolicy.Custom"/>.</summary>
    public ulong CustomOwnerId { get; set; }

    /// <summary>Steam Web API key, protected for the current user where the platform allows it.</summary>
    public string ProtectedSteamApiKey { get; set; } = "";

    /// <summary>Steam account name SteamCMD signs in with; empty for anonymous downloads.</summary>
    public string SteamCmdUser { get; set; } = "";

    /// <summary>Name of the profile last applied.</summary>
    public string ActiveProfile { get; set; } = "";

    /// <summary>Recent searches, newest first.</summary>
    public List<string> SearchHistory { get; set; } = [];

    /// <summary>Searches the user saved, by name.</summary>
    public Dictionary<string, string> SavedSearches { get; set; } = [];

    /// <summary>Interface theme: <c>system</c>, <c>light</c> or <c>dark</c>.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Whether to look for mod updates when the application starts.</summary>
    public bool CheckUpdatesOnStart { get; set; } = true;

    /// <summary>Maximum number of remembered searches.</summary>
    public const int HistoryLimit = 20;

    /// <summary>Records a search at the top of the history, removing older duplicates.</summary>
    public void RememberSearch(string query)
    {
        var text = (query ?? "").Trim();
        if (text.Length == 0)
        {
            return;
        }

        SearchHistory.RemoveAll(h => string.Equals(h, text, StringComparison.OrdinalIgnoreCase));
        SearchHistory.Insert(0, text);
        if (SearchHistory.Count > HistoryLimit)
        {
            SearchHistory.RemoveRange(HistoryLimit, SearchHistory.Count - HistoryLimit);
        }
    }
}
