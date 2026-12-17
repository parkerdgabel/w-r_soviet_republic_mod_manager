using System.Text.Json;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Settings;

namespace Wrsr.ModManager.Services.Library;

/// <summary>Stores profiles as one JSON file each, so they are easy to back up and share.</summary>
public sealed class ProfileStore
{
    private readonly string _folder;

    /// <summary>Creates a store over the given folder.</summary>
    public ProfileStore(string folder) => _folder = folder;

    /// <summary>All saved profiles, by name.</summary>
    public IReadOnlyList<Profile> List()
    {
        if (!Directory.Exists(_folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(_folder, "*.json")
            .Select(TryRead)
            .Where(p => p is not null)
            .Select(p => p!)
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The profile with the given name (case-insensitive), or null.</summary>
    public Profile? Find(string name) =>
        List().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Saves a profile, replacing one of the same name.</summary>
    public void Save(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.Name))
        {
            throw new ArgumentException("A profile needs a name.", nameof(profile));
        }

        AtomicFile.WriteAllText(PathOf(profile.Name), JsonSerializer.Serialize(profile, JsonDefaults.Options));
    }

    /// <summary>Deletes a profile. Returns false when there was none of that name.</summary>
    public bool Delete(string name)
    {
        var existing = Find(name);
        if (existing is null)
        {
            return false;
        }

        File.Delete(PathOf(existing.Name));
        return true;
    }

    /// <summary>Writes a profile to a file of the user's choosing.</summary>
    public void Export(Profile profile, string destinationFile) =>
        AtomicFile.WriteAllText(destinationFile, JsonSerializer.Serialize(profile, JsonDefaults.Options));

    /// <summary>
    /// Reads a profile from an exported file and saves it. Throws <see cref="InvalidDataException"/>
    /// when the file is not a profile.
    /// </summary>
    public Profile Import(string sourceFile)
    {
        var profile = TryRead(sourceFile) ?? throw new InvalidDataException($"'{sourceFile}' is not a profile file.");
        Save(profile);
        return profile;
    }

    private static Profile? TryRead(string file)
    {
        try
        {
            var loaded = JsonSerializer.Deserialize<Profile>(File.ReadAllText(file), JsonDefaults.Options);
            if (loaded is null || string.IsNullOrWhiteSpace(loaded.Name))
            {
                return null;
            }

            // Files edited by hand may omit fields; fill them in so the rest of the code can rely on them.
            return new Profile(
                loaded.Name.Trim(),
                loaded.Description ?? "",
                (loaded.EnabledMods ?? []).Distinct().Order().ToArray(),
                loaded.CreatedUtc,
                loaded.ModifiedUtc);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Escaping keeps any name usable as a file name and reversible.
    private string PathOf(string name) => Path.Combine(_folder, Uri.EscapeDataString(name.Trim()) + ".json");
}
