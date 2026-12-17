namespace Wrsr.ModManager.Services;

/// <summary>
/// The folders the manager keeps its own data in. Everything lives under one root so that
/// the application can be made portable, backed up or wiped by handling a single folder.
/// </summary>
public sealed class AppPaths
{
    /// <summary>Environment variable that overrides the data folder (portable installs, tests).</summary>
    public const string HomeVariable = "WRMM_HOME";

    /// <summary>Creates paths rooted at <paramref name="root"/>.</summary>
    public AppPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    /// <summary>The data folder itself.</summary>
    public string Root { get; }

    /// <summary>The settings file.</summary>
    public string SettingsFile => Path.Combine(Root, "settings.json");

    /// <summary>Default location of the mod library (can be moved in settings).</summary>
    public string DefaultLibrary => Path.Combine(Root, "library");

    /// <summary>Saved profiles.</summary>
    public string Profiles => Path.Combine(Root, "profiles");

    /// <summary>Cached Workshop metadata and preview images.</summary>
    public string Cache => Path.Combine(Root, "cache");

    /// <summary>The SteamCMD installation and its download area.</summary>
    public string SteamCmd => Path.Combine(Root, "steamcmd");

    /// <summary>Manifests and backups of installed loose-file packs.</summary>
    public string Packs => Path.Combine(Root, "packs");

    /// <summary>
    /// The default data folder: <c>WRMM_HOME</c> when set, otherwise
    /// <c>%LOCALAPPDATA%\WrsrModManager</c> on Windows and
    /// <c>$XDG_DATA_HOME/wrsr-mod-manager</c> (or <c>~/.local/share/wrsr-mod-manager</c>) elsewhere.
    /// </summary>
    public static AppPaths Default()
    {
        var overridden = Environment.GetEnvironmentVariable(HomeVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return new AppPaths(overridden);
        }

        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new AppPaths(Path.Combine(local, "WrsrModManager"));
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = string.IsNullOrWhiteSpace(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : xdg;
        return new AppPaths(Path.Combine(data, "wrsr-mod-manager"));
    }
}
