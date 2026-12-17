using System.Diagnostics;
using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services;

/// <summary>Starts the game and opens Steam pages, in the way each store expects.</summary>
public static class GameLauncher
{
    /// <summary>
    /// The command that starts a game copy: Steam copies go through the Steam client (so the
    /// overlay and Workshop sync work), every other copy starts its executable directly.
    /// </summary>
    public static ProcessStartInfo CreateStartInfo(GameInstall game)
    {
        if (game.Platform == StorePlatform.Steam)
        {
            return new ProcessStartInfo($"steam://rungameid/{GameIds.SteamAppId}") { UseShellExecute = true };
        }

        return new ProcessStartInfo(game.ExecutablePath) { WorkingDirectory = game.RootPath, UseShellExecute = true };
    }

    /// <summary>Starts the game. Returns false, with the reason, when it could not be started.</summary>
    public static bool TryLaunch(GameInstall game, out string error)
    {
        try
        {
            using var process = Process.Start(CreateStartInfo(game));
            error = "";
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException or PlatformNotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>The web address of an item's Workshop page.</summary>
    public static string WorkshopPageUrl(ulong id) => $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";

    /// <summary>The address that opens an item's Workshop page inside the Steam client.</summary>
    public static string SteamClientPageUrl(ulong id) => $"steam://url/CommunityFilePage/{id}";

    /// <summary>Opens a web address or <c>steam://</c> link with the system's default handler.</summary>
    public static bool TryOpen(string url)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
