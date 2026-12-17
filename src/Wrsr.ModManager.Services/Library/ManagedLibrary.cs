using System.Text.Json;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Settings;

namespace Wrsr.ModManager.Services.Library;

/// <summary>What the manager records about a mod it stores, next to the mod's own files.</summary>
public sealed class ModMetadata
{
    /// <summary>Workshop item id (or a locally assigned id for imported mods).</summary>
    public ulong Id { get; set; }

    /// <summary>Title at the time of installation.</summary>
    public string Title { get; set; } = "";

    /// <summary>How the mod got here: <c>workshop</c>, <c>import</c>, <c>adopted</c> or <c>steam-copy</c>.</summary>
    public string Source { get; set; } = "import";

    /// <summary>When the mod was added to the library.</summary>
    public DateTimeOffset InstalledUtc { get; set; }

    /// <summary>The Workshop's update time of the installed version; null when unknown.</summary>
    public DateTimeOffset? WorkshopUpdatedUtc { get; set; }

    /// <summary>The <c>$OWNER_ID</c> the mod shipped with, kept so a rewrite can be undone.</summary>
    public ulong OriginalOwnerId { get; set; }
}

/// <summary>
/// The manager's own mod store: one numerically named folder per mod, plus a <c>.meta</c> folder
/// with one small JSON file per mod. Mods here are inactive until deployed into the game.
/// </summary>
public sealed class ManagedLibrary
{
    /// <summary>First id handed out to imported mods that have no Workshop id.</summary>
    public const ulong FirstLocalId = 9_100_000_001;

    private const string MetaFolder = ".meta";
    private const string IncomingFolder = ".incoming";

    /// <summary>Opens (and creates, if needed) the library at <paramref name="path"/>.</summary>
    public ManagedLibrary(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        RootPath = Path.GetFullPath(path);
    }

    /// <summary>Folder the library lives in.</summary>
    public string RootPath { get; }

    /// <summary>Folder of the mod with the given id (whether or not it exists).</summary>
    public string ModPath(ulong id) => Path.Combine(RootPath, id.ToString());

    /// <summary>True when the library holds the mod.</summary>
    public bool Contains(ulong id) => Directory.Exists(ModPath(id));

    /// <summary>Ids of all mods in the library, ascending.</summary>
    public IReadOnlyList<ulong> Ids()
    {
        if (!Directory.Exists(RootPath))
        {
            return [];
        }

        return Directory.EnumerateDirectories(RootPath)
            .Select(Path.GetFileName)
            .Select(name => ulong.TryParse(name, out var id) ? id : 0UL)
            .Where(id => id != 0)
            .Order()
            .ToList();
    }

    /// <summary>Reads a mod's metadata; missing or damaged metadata yields a blank record for the id.</summary>
    public ModMetadata ReadMetadata(ulong id)
    {
        var file = MetadataPath(id);
        try
        {
            if (File.Exists(file))
            {
                var loaded = JsonSerializer.Deserialize<ModMetadata>(File.ReadAllText(file), JsonDefaults.Options);
                if (loaded is not null)
                {
                    loaded.Id = id;
                    loaded.Title ??= "";
                    loaded.Source ??= "import";
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return new ModMetadata { Id = id };
    }

    /// <summary>Writes a mod's metadata.</summary>
    public void WriteMetadata(ModMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        AtomicFile.WriteAllText(MetadataPath(metadata.Id), JsonSerializer.Serialize(metadata, JsonDefaults.Options));
    }

    /// <summary>
    /// Adds a mod folder to the library, replacing any existing copy of the same id.
    /// The id is taken from <paramref name="id"/>, else from the folder's <c>workshopconfig.ini</c>,
    /// else from a numeric folder name, else a new local id is assigned.
    /// </summary>
    /// <param name="sourceFolder">Folder containing the mod's files.</param>
    /// <param name="source">Where the mod came from (see <see cref="ModMetadata.Source"/>).</param>
    /// <param name="id">The id to store it under, or 0 to work it out.</param>
    /// <param name="workshopUpdatedUtc">The Workshop's update time of this version, when known.</param>
    /// <param name="move">Move the folder instead of copying it.</param>
    /// <returns>The id the mod was stored under.</returns>
    public ulong Import(string sourceFolder, string source, ulong id = 0, DateTimeOffset? workshopUpdatedUtc = null, bool move = false)
    {
        if (!Directory.Exists(sourceFolder))
        {
            throw new DirectoryNotFoundException($"The folder '{sourceFolder}' does not exist.");
        }

        var snapshot = ModFolderReader.Read(sourceFolder);
        var config = WorkshopConfigModule.Parse(snapshot.ConfigText);

        if (id == 0)
        {
            id = config.ItemId != 0
                ? config.ItemId
                : ulong.TryParse(snapshot.FolderName, out var fromName) && fromName != 0
                    ? fromName
                    : NextLocalId();
        }

        Directory.CreateDirectory(RootPath);
        var destination = ModPath(id);
        var staging = Path.Combine(RootPath, IncomingFolder, id + "-" + Guid.NewGuid().ToString("N")[..8]);

        // Stage first, then swap, so a failed copy never destroys the copy already in the library.
        if (move)
        {
            FileOps.MoveDirectory(sourceFolder, staging);
        }
        else
        {
            FileOps.CopyDirectory(sourceFolder, staging);
        }

        var previous = Contains(id) ? ReadMetadata(id) : null;
        FileOps.DeleteDirectory(destination);
        Directory.Move(staging, destination);
        CleanIncoming();

        WriteMetadata(new ModMetadata
        {
            Id = id,
            Title = string.IsNullOrWhiteSpace(config.Name) ? snapshot.FolderName : config.Name.Trim(),
            Source = source,
            InstalledUtc = DateTimeOffset.UtcNow,
            WorkshopUpdatedUtc = workshopUpdatedUtc,
            OriginalOwnerId = previous is { OriginalOwnerId: not 0 } ? previous.OriginalOwnerId : config.OwnerId,
        });

        return id;
    }

    /// <summary>
    /// Adds a mod from a <c>.zip</c> archive. The mod is taken from the folder inside the archive
    /// that holds <c>workshopconfig.ini</c>, or from the archive root when there is none.
    /// </summary>
    public ulong ImportZip(string zipPath, string source = "import")
    {
        var extracted = Path.Combine(RootPath, IncomingFolder, "zip-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            FileOps.ExtractZip(zipPath, extracted);
            return Import(FindModRoot(extracted), source, move: true);
        }
        finally
        {
            FileOps.DeleteDirectory(extracted);
            CleanIncoming();
        }
    }

    /// <summary>Deletes a mod and its metadata from the library. Undeploy it first.</summary>
    public void Remove(ulong id)
    {
        FileOps.DeleteDirectory(ModPath(id));
        var metadata = MetadataPath(id);
        if (File.Exists(metadata))
        {
            File.Delete(metadata);
        }
    }

    /// <summary>The next unused id in the range reserved for mods without a Workshop id.</summary>
    public ulong NextLocalId()
    {
        var highest = Ids().Where(i => i >= FirstLocalId).DefaultIfEmpty(FirstLocalId - 1).Max();
        return highest + 1;
    }

    /// <summary>
    /// The folder inside an extracted archive that is the mod: the shallowest one containing
    /// <c>workshopconfig.ini</c>, else a single top-level folder, else the root.
    /// </summary>
    internal static string FindModRoot(string extracted)
    {
        var config = Directory.EnumerateFiles(extracted, "*", SearchOption.AllDirectories)
            .Where(f => string.Equals(Path.GetFileName(f), GameIds.WorkshopConfigFileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar))
            .FirstOrDefault();
        if (config is not null)
        {
            return Path.GetDirectoryName(config)!;
        }

        var directories = Directory.GetDirectories(extracted);
        return directories.Length == 1 && Directory.GetFiles(extracted).Length == 0 ? directories[0] : extracted;
    }

    private string MetadataPath(ulong id) => Path.Combine(RootPath, MetaFolder, id + ".json");

    private void CleanIncoming()
    {
        var incoming = Path.Combine(RootPath, IncomingFolder);
        if (Directory.Exists(incoming) && !Directory.EnumerateFileSystemEntries(incoming).Any())
        {
            Directory.Delete(incoming);
        }
    }
}
