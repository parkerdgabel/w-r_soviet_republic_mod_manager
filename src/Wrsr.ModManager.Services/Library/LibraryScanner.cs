using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Library;

/// <summary>Everything found on disk in one pass.</summary>
/// <param name="Mods">Every mod: Steam subscriptions, managed mods and foreign folders.</param>
/// <param name="Deployed">What currently occupies the game's <c>workshop_wip</c> folder.</param>
/// <param name="InstalledVersions">Per Workshop item, the author's update time of the installed copy.</param>
public sealed record LibrarySnapshot(
    IReadOnlyList<InstalledMod> Mods,
    IReadOnlyList<DeployedEntry> Deployed,
    IReadOnlyDictionary<ulong, DateTimeOffset> InstalledVersions);

/// <summary>Scans the game folder, the Steam Workshop folder and the managed library.</summary>
public static class LibraryScanner
{
    /// <summary>Reads the current state of all mod locations for a game copy.</summary>
    public static LibrarySnapshot Scan(GameInstall game, ManagedLibrary library)
    {
        var mods = new List<InstalledMod>();
        var versions = new Dictionary<ulong, DateTimeOffset>();
        var deployed = InspectDeployed(game, library);
        var ours = deployed.Where(d => d.Kind != DeployedKind.Foreign).Select(d => d.ModId).ToHashSet();

        // 1. Steam subscriptions: always loaded by the game.
        if (!string.IsNullOrEmpty(game.SteamWorkshopPath) && Directory.Exists(game.SteamWorkshopPath))
        {
            foreach (var folder in NumericFolders(game.SteamWorkshopPath))
            {
                mods.Add(ModScan.Classify(ModFolderReader.Read(folder), ModOrigin.SteamSubscribed, true));
            }

            // <library>/steamapps/workshop/appworkshop_<appid>.acf sits two levels above the content folder.
            var acf = Path.GetFullPath(Path.Combine(game.SteamWorkshopPath, "..", "..", $"appworkshop_{GameIds.SteamAppId}.acf"));
            if (File.Exists(acf))
            {
                foreach (var item in SteamFiles.WorkshopItems(ReadText(acf)))
                {
                    versions[item.Id] = item.TimeUpdated;
                }
            }
        }

        // 2. Managed mods: enabled exactly when the manager has deployed them.
        foreach (var id in library.Ids())
        {
            mods.Add(ModScan.Classify(ModFolderReader.Read(library.ModPath(id)), ModOrigin.Managed, ours.Contains(id)));

            // A managed copy is what the game loads, so its version wins over a stale Steam record.
            if (library.ReadMetadata(id).WorkshopUpdatedUtc is { } updated)
            {
                versions[id] = updated;
            }
        }

        // 3. Folders in workshop_wip that the manager did not create.
        if (Directory.Exists(game.WorkshopWipPath))
        {
            foreach (var folder in Directory.EnumerateDirectories(game.WorkshopWipPath))
            {
                var name = Path.GetFileName(folder);
                var numeric = ulong.TryParse(name, out var id) && id != 0;
                if (numeric && ours.Contains(id))
                {
                    continue;
                }

                mods.Add(ModScan.Classify(ModFolderReader.Read(folder), ModOrigin.LocalWip, numeric));
            }
        }

        return new LibrarySnapshot(mods, deployed, versions);
    }

    /// <summary>Classifies every numeric folder in <c>workshop_wip</c> as the manager's link, its copy, or foreign.</summary>
    public static IReadOnlyList<DeployedEntry> InspectDeployed(GameInstall game, ManagedLibrary library)
    {
        var entries = new List<DeployedEntry>();
        if (!Directory.Exists(game.WorkshopWipPath))
        {
            return entries;
        }

        foreach (var folder in EnumerateEntries(game.WorkshopWipPath))
        {
            if (!ulong.TryParse(Path.GetFileName(folder), out var id) || id == 0)
            {
                continue;
            }

            DeployedKind kind;
            if (DirectoryLink.IsLink(folder))
            {
                var target = DirectoryLink.GetTarget(folder);
                kind = target is not null && FileOps.IsInside(library.RootPath, target) ? DeployedKind.Link : DeployedKind.Foreign;
            }
            else
            {
                kind = File.Exists(Path.Combine(folder, Deployment.MarkerFileName)) ? DeployedKind.Copy : DeployedKind.Foreign;
            }

            entries.Add(new DeployedEntry(id, kind));
        }

        return entries.OrderBy(e => e.ModId).ToList();
    }

    private static IEnumerable<string> NumericFolders(string parent) =>
        Directory.EnumerateDirectories(parent).Where(d => ulong.TryParse(Path.GetFileName(d), out var id) && id != 0);

    /// <summary>Directories including dangling links, which <see cref="Directory.EnumerateDirectories(string)"/> can miss.</summary>
    private static IEnumerable<string> EnumerateEntries(string parent) =>
        Directory.EnumerateFileSystemEntries(parent).Where(e => Directory.Exists(e) || DirectoryLink.IsLink(e));

    private static string ReadText(string path)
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
