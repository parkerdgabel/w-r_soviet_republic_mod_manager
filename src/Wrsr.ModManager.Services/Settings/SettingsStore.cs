using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wrsr.ModManager.Services.Settings;

/// <summary>Loads and saves <see cref="AppSettings"/> and keeps the Steam Web API key out of plain sight.</summary>
public sealed class SettingsStore
{
    /// <summary>Environment variable that supplies the Steam Web API key, taking precedence over the stored one.</summary>
    public const string ApiKeyVariable = "WRMM_STEAM_API_KEY";

    private const string DpapiPrefix = "dpapi:";
    private const string PlainPrefix = "plain:";

    private readonly AppPaths _paths;

    /// <summary>Creates a store reading and writing the settings file of <paramref name="paths"/>.</summary>
    public SettingsStore(AppPaths paths) => _paths = paths;

    /// <summary>
    /// Reads the settings. A missing or unreadable file yields defaults, so a damaged file
    /// never prevents the application from starting.
    /// </summary>
    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_paths.SettingsFile))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_paths.SettingsFile), JsonDefaults.Options);
                if (loaded is not null)
                {
                    loaded.SearchHistory ??= [];
                    loaded.SavedSearches ??= [];
                    loaded.GamePath ??= "";
                    loaded.LibraryPath ??= "";
                    loaded.ProtectedSteamApiKey ??= "";
                    loaded.SteamCmdUser ??= "";
                    loaded.ActiveProfile ??= "";
                    loaded.Theme ??= "system";
                    return loaded;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Fall through to defaults.
        }

        return new AppSettings();
    }

    /// <summary>Writes the settings, replacing the file atomically.</summary>
    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        AtomicFile.WriteAllText(_paths.SettingsFile, JsonSerializer.Serialize(settings, JsonDefaults.Options));
    }

    /// <summary>
    /// The Steam Web API key to use: the <c>WRMM_STEAM_API_KEY</c> environment variable when set,
    /// otherwise the key stored in <paramref name="settings"/>. Empty when there is none.
    /// </summary>
    public static string GetSteamApiKey(AppSettings settings)
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(ApiKeyVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return fromEnvironment.Trim();
        }

        return Unprotect(settings.ProtectedSteamApiKey);
    }

    /// <summary>Stores a Steam Web API key in <paramref name="settings"/>; an empty key clears it.</summary>
    public static void SetSteamApiKey(AppSettings settings, string key)
    {
        settings.ProtectedSteamApiKey = string.IsNullOrWhiteSpace(key) ? "" : Protect(key.Trim());
    }

    internal static string Protect(string secret)
    {
        if (OperatingSystem.IsWindows())
        {
            return DpapiPrefix + Convert.ToBase64String(ProtectWindows(Encoding.UTF8.GetBytes(secret)));
        }

        // No user-bound key store is assumed elsewhere; the settings file itself is the protection.
        return PlainPrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));
    }

    internal static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return "";
        }

        try
        {
            if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                return OperatingSystem.IsWindows()
                    ? Encoding.UTF8.GetString(UnprotectWindows(Convert.FromBase64String(stored[DpapiPrefix.Length..])))
                    : "";
            }

            if (stored.StartsWith(PlainPrefix, StringComparison.Ordinal))
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(stored[PlainPrefix.Length..]));
            }
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        {
            // A key protected for another user or machine cannot be read; treat it as absent.
        }

        return "";
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}

/// <summary>JSON conventions shared by every file the manager writes.</summary>
internal static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };
}

/// <summary>Writes files so that a crash mid-write never leaves a half-written file behind.</summary>
internal static class AtomicFile
{
    public static void WriteAllText(string path, string content) => WriteAllBytes(path, new UTF8Encoding(false).GetBytes(content));

    public static void WriteAllBytes(string path, byte[] content)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }
}
