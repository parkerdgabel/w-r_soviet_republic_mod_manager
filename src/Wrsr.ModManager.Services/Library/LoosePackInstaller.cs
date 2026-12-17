using System.Text.Json;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Settings;

namespace Wrsr.ModManager.Services.Library;

/// <summary>A record of the files one loose-file pack placed into the game folder.</summary>
public sealed class LoosePack
{
    /// <summary>Name chosen at installation; unique among installed packs.</summary>
    public string Name { get; set; } = "";

    /// <summary>When the pack was installed.</summary>
    public DateTimeOffset InstalledUtc { get; set; }

    /// <summary>Total size of the pack's files.</summary>
    public long SizeBytes { get; set; }

    /// <summary>The files the pack wrote, relative to <c>media_soviet</c>.</summary>
    public List<LoosePackFile> Files { get; set; } = [];
}

/// <summary>One file written by a loose-file pack.</summary>
public sealed class LoosePackFile
{
    /// <summary>Path relative to <c>media_soviet</c>, with forward slashes.</summary>
    public string Path { get; set; } = "";

    /// <summary>True when the pack replaced a file that already existed (which was backed up).</summary>
    public bool ReplacedOriginal { get; set; }
}

/// <summary>
/// Installs mods that are not Workshop items but loose files meant to be copied over the game's
/// <c>media_soviet</c> folder (texture replacements, music, sound packs). Every file written is
/// recorded, and every file replaced is backed up, so a pack can be removed cleanly.
/// </summary>
public sealed class LoosePackInstaller
{
    private readonly string _packsFolder;

    /// <summary>Creates an installer keeping its manifests and backups in <paramref name="packsFolder"/>.</summary>
    public LoosePackInstaller(string packsFolder) => _packsFolder = packsFolder;

    /// <summary>The packs currently installed.</summary>
    public IReadOnlyList<LoosePack> List()
    {
        if (!Directory.Exists(_packsFolder))
        {
            return [];
        }

        var packs = new List<LoosePack>();
        foreach (var file in Directory.EnumerateFiles(_packsFolder, "*.json"))
        {
            try
            {
                var pack = JsonSerializer.Deserialize<LoosePack>(File.ReadAllText(file), JsonDefaults.Options);
                if (pack is not null && !string.IsNullOrWhiteSpace(pack.Name))
                {
                    pack.Files ??= [];
                    packs.Add(pack);
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
            }
        }

        return packs.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Installs a pack from a folder or <c>.zip</c> archive. If the source contains a
    /// <c>media_soviet</c> folder, its content is used; otherwise the source itself is taken to
    /// mirror <c>media_soviet</c>.
    /// </summary>
    /// <param name="source">Folder or zip archive.</param>
    /// <param name="name">Name to install it under; must not be in use.</param>
    /// <param name="game">The game copy to install into.</param>
    /// <param name="dryRun">Report what would be written without changing anything.</param>
    /// <returns>The manifest of the (would-be) installed pack.</returns>
    public LoosePack Install(string source, string name, GameInstall game, bool dryRun = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (List().Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException($"A pack named '{name}' is already installed. Remove it first or choose another name.");
        }

        string? extracted = null;
        try
        {
            var root = source;
            if (File.Exists(source))
            {
                extracted = Path.Combine(_packsFolder, ".incoming-" + Guid.NewGuid().ToString("N")[..8]);
                FileOps.ExtractZip(source, extracted);
                root = extracted;
            }
            else if (!Directory.Exists(source))
            {
                throw new FileNotFoundException($"'{source}' is neither a folder nor a zip archive.");
            }

            var contentRoot = FindContentRoot(root);
            var pack = new LoosePack { Name = name.Trim(), InstalledUtc = DateTimeOffset.UtcNow };
            var backupRoot = BackupFolder(pack.Name);

            foreach (var file in Directory.EnumerateFiles(contentRoot, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(contentRoot, file).Replace('\\', '/');
                var target = FileOps.ResolveInside(game.MediaPath, relative);
                var replaces = File.Exists(target);
                pack.Files.Add(new LoosePackFile { Path = relative, ReplacedOriginal = replaces });
                pack.SizeBytes += new FileInfo(file).Length;

                if (dryRun)
                {
                    continue;
                }

                if (replaces)
                {
                    var backup = FileOps.ResolveInside(backupRoot, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(target, backup, overwrite: true);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, overwrite: true);
            }

            if (pack.Files.Count == 0)
            {
                throw new InvalidDataException("The pack contains no files.");
            }

            if (!dryRun)
            {
                AtomicFile.WriteAllText(ManifestPath(pack.Name), JsonSerializer.Serialize(pack, JsonDefaults.Options));
            }

            return pack;
        }
        finally
        {
            if (extracted is not null)
            {
                FileOps.DeleteDirectory(extracted);
            }
        }
    }

    /// <summary>
    /// Removes a pack: deletes the files it added and restores the files it replaced.
    /// Returns false when no pack of that name is installed.
    /// </summary>
    public bool Uninstall(string name, GameInstall game)
    {
        var pack = List().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (pack is null)
        {
            return false;
        }

        var backupRoot = BackupFolder(pack.Name);
        foreach (var file in pack.Files)
        {
            var target = FileOps.ResolveInside(game.MediaPath, file.Path);
            var backup = FileOps.ResolveInside(backupRoot, file.Path);

            if (file.ReplacedOriginal && File.Exists(backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(backup, target, overwrite: true);
            }
            else if (File.Exists(target))
            {
                File.Delete(target);
                RemoveEmptyParents(Path.GetDirectoryName(target)!, game.MediaPath);
            }
        }

        FileOps.DeleteDirectory(backupRoot);
        File.Delete(ManifestPath(pack.Name));
        return true;
    }

    /// <summary>A stable synthetic id for a pack, so packs can sit in the same lists as Workshop items.</summary>
    public static ulong PackId(string name)
    {
        // FNV-1a over the lower-cased name, placed in a range no Workshop id will reach.
        var hash = 2166136261u;
        foreach (var ch in name.ToLowerInvariant())
        {
            hash = (hash ^ ch) * 16777619u;
        }

        return 0xFFFF_0000_0000_0000UL | hash;
    }

    /// <summary>Describes an installed pack as a mod, for listing and searching.</summary>
    public static InstalledMod Describe(LoosePack pack, GameInstall game) =>
        new(
            PackId(pack.Name),
            pack.Name,
            $"Loose-file pack: {pack.Files.Count} files copied into media_soviet, {pack.Files.Count(f => f.ReplacedOriginal)} of them replacing game files.",
            ModCategory.LoosePack,
            ModOrigin.LoosePack,
            0,
            [],
            [],
            [],
            game.MediaPath,
            pack.SizeBytes,
            pack.Files.Count,
            pack.InstalledUtc,
            true,
            pack.Files.Any(f => f.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)),
            "",
            []);

    private static string FindContentRoot(string root)
    {
        var media = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
            .Where(d => string.Equals(Path.GetFileName(d), GameIds.MediaFolderName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.Length)
            .FirstOrDefault();
        return media ?? root;
    }

    private static void RemoveEmptyParents(string directory, string stopAt)
    {
        while (FileOps.IsInside(stopAt, directory)
               && !string.Equals(Path.GetFullPath(directory), Path.GetFullPath(stopAt), StringComparison.OrdinalIgnoreCase)
               && Directory.Exists(directory)
               && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
            directory = Path.GetDirectoryName(directory)!;
        }
    }

    private string ManifestPath(string name) => Path.Combine(_packsFolder, Uri.EscapeDataString(name) + ".json");

    private string BackupFolder(string name) => Path.Combine(_packsFolder, Uri.EscapeDataString(name) + ".backup");
}
