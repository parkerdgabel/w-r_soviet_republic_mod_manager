using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Library;

/// <summary>Reads a mod folder from disk into the snapshot the core classifies.</summary>
public static class ModFolderReader
{
    /// <summary>
    /// Lists the folder's files and reads its <c>workshopconfig.ini</c>. Unreadable files are
    /// skipped rather than failing the whole scan.
    /// </summary>
    public static ModFolderSnapshot Read(string path)
    {
        var files = new List<ModFileEntry>();
        var config = "";

        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(path, file).Replace('\\', '/');
                if (relative == Deployment.MarkerFileName)
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(file);
                    files.Add(new ModFileEntry(relative, info.Length, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)));

                    if (string.Equals(relative, GameIds.WorkshopConfigFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        config = WorkshopConfigModule.Decode(File.ReadAllBytes(file)).Text;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip files that vanish or cannot be read mid-scan.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unreadable folder is reported as empty; the classifier flags it.
        }

        return new ModFolderSnapshot(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path, files.ToArray(), config);
    }
}
