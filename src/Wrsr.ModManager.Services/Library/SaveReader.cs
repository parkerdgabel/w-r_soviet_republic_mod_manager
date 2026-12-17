using System.IO.Compression;
using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Library;

/// <summary>Reads the game's saved games to find out which mods each one needs.</summary>
public static class SaveReader
{
    /// <summary>Summarises every save of a game copy, newest first.</summary>
    public static IReadOnlyList<SaveSummary> ReadAll(GameInstall game)
    {
        var saves = new List<SaveSummary>();
        if (!Directory.Exists(game.SavePath))
        {
            return saves;
        }

        foreach (var folder in Directory.EnumerateDirectories(game.SavePath))
        {
            var header = Path.Combine(folder, "header.bin");
            if (File.Exists(header))
            {
                saves.Add(SaveGame.Summarize(
                    Path.GetFileName(folder),
                    folder,
                    new DateTimeOffset(File.GetLastWriteTimeUtc(header), TimeSpan.Zero),
                    ReadBytes(header),
                    ReadText(Path.Combine(folder, "script.ini"))));
            }
        }

        // The game can also keep a save as a zip archive of the same files.
        foreach (var zip in Directory.EnumerateFiles(game.SavePath, "*.zip"))
        {
            try
            {
                using var archive = ZipFile.OpenRead(zip);
                var header = archive.Entries.FirstOrDefault(e => e.Name.Equals("header.bin", StringComparison.OrdinalIgnoreCase));
                if (header is null)
                {
                    continue;
                }

                var script = archive.Entries.FirstOrDefault(e => e.Name.Equals("script.ini", StringComparison.OrdinalIgnoreCase));
                saves.Add(SaveGame.Summarize(
                    Path.GetFileNameWithoutExtension(zip),
                    zip,
                    new DateTimeOffset(File.GetLastWriteTimeUtc(zip), TimeSpan.Zero),
                    ReadEntry(header),
                    script is null ? "" : System.Text.Encoding.UTF8.GetString(ReadEntry(script))));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Skip archives that are not readable saves.
            }
        }

        return saves.OrderByDescending(s => s.SavedUtc).ToList();
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static byte[] ReadBytes(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
