using System.Text.Json;
using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Discovery;

/// <summary>The machine-specific locations discovery looks in; replaceable for tests.</summary>
public sealed class DiscoveryEnvironment
{
    /// <summary>The user's home folder.</summary>
    public string HomeDirectory { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary><c>%ProgramData%</c> (where the Epic launcher keeps its manifests); empty when not applicable.</summary>
    public string ProgramData { get; init; } = OperatingSystem.IsWindows()
        ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
        : "";

    /// <summary>Additional folders to check for a Steam installation.</summary>
    public IReadOnlyList<string> ExtraSteamRoots { get; init; } = [];
}

/// <summary>What is known about the local Steam installation.</summary>
/// <param name="RootPath">Folder Steam is installed in.</param>
/// <param name="LocalUserId">SteamID64 of the most recent user, or 0.</param>
public sealed record SteamInstallation(string RootPath, ulong LocalUserId);

/// <summary>
/// Finds copies of the game installed through Steam, GOG or Epic, and validates folders
/// chosen by hand. All stores end up as the same <see cref="GameInstall"/>.
/// </summary>
public sealed class GameLocator
{
    private const string SteamKey = @"Software\Valve\Steam";
    private const string SteamMachineKey = @"SOFTWARE\Valve\Steam";
    private const string GogKey = @"SOFTWARE\GOG.com\Games\" + GameIds.GogProductId;

    private readonly IRegistry _registry;
    private readonly DiscoveryEnvironment _environment;

    /// <summary>Creates a locator for the current machine.</summary>
    public GameLocator()
        : this(SystemRegistry.Create(), new DiscoveryEnvironment())
    {
    }

    /// <summary>Creates a locator over the given registry and environment.</summary>
    public GameLocator(IRegistry registry, DiscoveryEnvironment environment)
    {
        _registry = registry;
        _environment = environment;
    }

    /// <summary>Finds every installed copy of the game, Steam first. Each folder is listed once.</summary>
    public IReadOnlyList<GameInstall> FindAll()
    {
        var found = new List<GameInstall>();
        found.AddRange(FindSteam());
        found.AddRange(FindGog());
        found.AddRange(FindEpic());

        return found
            .GroupBy(g => NormalizePath(g.RootPath), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    /// <summary>
    /// Builds a <see cref="GameInstall"/> for a folder the user picked. The folder may be the game
    /// folder itself, its <c>media_soviet</c> folder or anything inside it. Returns null when the
    /// folder is not a copy of the game.
    /// </summary>
    public GameInstall? FromPath(string path, StorePlatform platform = StorePlatform.Standalone)
    {
        var root = FindGameRoot(path);
        if (root is null)
        {
            return null;
        }

        // A folder inside a Steam library is a Steam copy, whatever the caller assumed.
        foreach (var steam in FindSteam())
        {
            if (string.Equals(NormalizePath(steam.RootPath), NormalizePath(root), StringComparison.OrdinalIgnoreCase))
            {
                return steam;
            }
        }

        return Describe(root, platform, steamWorkshopPath: "", buildId: "");
    }

    /// <summary>Locates the Steam client, or returns null when it is not installed.</summary>
    public SteamInstallation? FindSteamInstallation()
    {
        foreach (var root in SteamRootCandidates())
        {
            if (Directory.Exists(Path.Combine(root, "steamapps")) || File.Exists(Path.Combine(root, "config", "loginusers.vdf")))
            {
                var users = Path.Combine(root, "config", "loginusers.vdf");
                var user = File.Exists(users) ? SteamFiles.MostRecentUser(SafeRead(users)) : 0UL;
                return new SteamInstallation(root, user);
            }
        }

        return null;
    }

    private IEnumerable<string> SteamRootCandidates()
    {
        var candidates = new List<string?>
        {
            _registry.GetString(RegistryRoot.CurrentUser, SteamKey, "SteamPath"),
            _registry.GetString(RegistryRoot.LocalMachine, SteamMachineKey, "InstallPath"),
        };
        candidates.AddRange(_environment.ExtraSteamRoots);

        var home = _environment.HomeDirectory;
        if (!string.IsNullOrEmpty(home))
        {
            // Linux (native client, Flatpak) and macOS locations, for players running the game through Proton.
            candidates.Add(Path.Combine(home, ".steam", "steam"));
            candidates.Add(Path.Combine(home, ".local", "share", "Steam"));
            candidates.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
            candidates.Add(Path.Combine(home, "Library", "Application Support", "Steam"));
        }

        return candidates
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => NormalizePath(c!))
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private IEnumerable<GameInstall> FindSteam()
    {
        foreach (var steamRoot in SteamRootCandidates())
        {
            var libraries = new List<string> { steamRoot };
            foreach (var listing in new[]
                     {
                         Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
                         Path.Combine(steamRoot, "config", "libraryfolders.vdf"),
                     })
            {
                if (File.Exists(listing))
                {
                    libraries.AddRange(SteamFiles.LibraryPaths(SafeRead(listing)));
                }
            }

            foreach (var library in libraries.Select(NormalizePath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var manifestPath = Path.Combine(library, "steamapps", $"appmanifest_{GameIds.SteamAppId}.acf");
                if (!File.Exists(manifestPath) || !SteamFiles.TryReadAppManifest(SafeRead(manifestPath), out var manifest))
                {
                    continue;
                }

                var root = FindGameRoot(Path.Combine(library, "steamapps", "common", manifest.InstallDir));
                if (root is null)
                {
                    continue;
                }

                var workshop = Path.Combine(library, "steamapps", "workshop", "content", GameIds.SteamAppId.ToString());
                yield return Describe(root, StorePlatform.Steam, workshop, manifest.BuildId);
            }
        }
    }

    private IEnumerable<GameInstall> FindGog()
    {
        var path = _registry.GetString(RegistryRoot.LocalMachine, GogKey, "path")
                   ?? _registry.GetString(RegistryRoot.LocalMachine, GogKey, "workingDir");
        var root = path is null ? null : FindGameRoot(path);
        if (root is not null)
        {
            yield return Describe(root, StorePlatform.Gog, "", "");
        }
    }

    private IEnumerable<GameInstall> FindEpic()
    {
        if (string.IsNullOrEmpty(_environment.ProgramData))
        {
            yield break;
        }

        var manifests = Path.Combine(_environment.ProgramData, "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(manifests))
        {
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(manifests, "*.item"))
        {
            string? location = null;
            try
            {
                using var document = JsonDocument.Parse(SafeRead(file));
                if (document.RootElement.TryGetProperty("InstallLocation", out var element))
                {
                    location = element.GetString();
                }
            }
            catch (JsonException)
            {
                // Not a manifest we can read; ignore it.
            }

            // The launcher lists every installed game; keep the one that actually is this game.
            var root = string.IsNullOrWhiteSpace(location) ? null : FindGameRoot(location);
            if (root is not null)
            {
                yield return Describe(root, StorePlatform.Epic, "", "");
            }
        }
    }

    /// <summary>
    /// Walks up from <paramref name="path"/> to the folder that contains <c>media_soviet</c>.
    /// Returns null when no such folder is found within a few levels.
    /// </summary>
    internal static string? FindGameRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        DirectoryInfo? current;
        try
        {
            current = new DirectoryInfo(NormalizePath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        for (var depth = 0; depth < 4 && current is not null; depth++, current = current.Parent)
        {
            if (current.Exists && FindChild(current.FullName, GameIds.MediaFolderName, directory: true) is not null)
            {
                return current.FullName;
            }
        }

        return null;
    }

    private static GameInstall Describe(string root, StorePlatform platform, string steamWorkshopPath, string buildId)
    {
        var media = FindChild(root, GameIds.MediaFolderName, directory: true) ?? Path.Combine(root, GameIds.MediaFolderName);
        var executable = FindChild(root, GameIds.ExecutableName, directory: false) ?? Path.Combine(root, GameIds.ExecutableName);

        return new GameInstall(
            platform,
            root,
            media,
            Path.Combine(media, GameIds.WorkshopWipFolderName),
            Path.Combine(media, "save"),
            steamWorkshopPath,
            executable,
            buildId);
    }

    /// <summary>Finds a child by name ignoring case, so the same code works on case-sensitive file systems.</summary>
    private static string? FindChild(string parent, string name, bool directory)
    {
        var exact = Path.Combine(parent, name);
        if (directory ? Directory.Exists(exact) : File.Exists(exact))
        {
            return exact;
        }

        try
        {
            var entries = directory ? Directory.EnumerateDirectories(parent) : Directory.EnumerateFiles(parent);
            return entries.FirstOrDefault(e => string.Equals(Path.GetFileName(e), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path.Trim().Trim('"'));
        return full.Length > 3 ? full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : full;
    }

    private static string SafeRead(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
