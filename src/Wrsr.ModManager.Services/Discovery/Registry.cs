using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Wrsr.ModManager.Services.Discovery;

/// <summary>The registry hives the manager reads.</summary>
public enum RegistryRoot
{
    /// <summary><c>HKEY_CURRENT_USER</c>.</summary>
    CurrentUser,

    /// <summary><c>HKEY_LOCAL_MACHINE</c> (32-bit and 64-bit views are both consulted).</summary>
    LocalMachine,
}

/// <summary>Read-only access to the Windows registry, abstracted so discovery can be tested anywhere.</summary>
public interface IRegistry
{
    /// <summary>Reads a string value, or returns null when the key or value does not exist.</summary>
    string? GetString(RegistryRoot root, string subKey, string name);
}

/// <summary>A registry with nothing in it, used on systems that have none.</summary>
public sealed class EmptyRegistry : IRegistry
{
    /// <inheritdoc />
    public string? GetString(RegistryRoot root, string subKey, string name) => null;
}

/// <summary>The real Windows registry.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsRegistry : IRegistry
{
    /// <inheritdoc />
    public string? GetString(RegistryRoot root, string subKey, string name)
    {
        var hive = root == RegistryRoot.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;

        // Stores register themselves in the 32-bit view; check both so either layout is found.
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(subKey);
                if (key?.GetValue(name) is string value && value.Length > 0)
                {
                    return value;
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                // Unreadable keys are treated as absent.
            }
        }

        return null;
    }
}

/// <summary>Chooses the registry implementation for the current system.</summary>
public static class SystemRegistry
{
    /// <summary>The Windows registry on Windows, an empty one elsewhere.</summary>
    public static IRegistry Create() => OperatingSystem.IsWindows() ? new WindowsRegistry() : new EmptyRegistry();
}
