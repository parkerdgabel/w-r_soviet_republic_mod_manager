using System.Text;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Discovery;
using Wrsr.ModManager.Services.Workshop;

namespace Wrsr.ModManager.TestSupport;

/// <summary>A registry backed by a dictionary.</summary>
public sealed class FakeRegistry : IRegistry
{
    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public void Set(RegistryRoot root, string subKey, string name, string value) => _values[$"{root}|{subKey}|{name}"] = value;

    public string? GetString(RegistryRoot root, string subKey, string name) =>
        _values.TryGetValue($"{root}|{subKey}|{name}", out var value) ? value : null;
}

/// <summary>
/// A throw-away machine: a home folder with (optionally) a Steam client, copies of the game, mods,
/// saves, and the manager's own data folder. Everything lives under one temporary folder.
/// </summary>
public sealed class GameFixture : IDisposable
{
    public const ulong LocalSteamUser = 76561198000000001;
    public const string GogKey = @"SOFTWARE\GOG.com\Games\1860281269";

    public GameFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "wrmm-tests", Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Home);
        Directory.CreateDirectory(ProgramData);
        Paths = new AppPaths(Path.Combine(Root, "data"));
        Steam = new FakeSteam();
    }

    public string Root { get; }

    public string Home => Path.Combine(Root, "home");

    public string ProgramData => Path.Combine(Root, "programdata");

    public string SteamRoot => Path.Combine(Home, ".local", "share", "Steam");

    public string SteamWorkshopContent => Path.Combine(SteamRoot, "steamapps", "workshop", "content", "784150");

    public AppPaths Paths { get; }

    private readonly Dictionary<ulong, DateTimeOffset> _subscriptionTimes = [];

    public FakeRegistry Registry { get; } = new();

    public FakeSteam Steam { get; }

    public GameLocator Locator => new(Registry, new DiscoveryEnvironment { HomeDirectory = Home, ProgramData = ProgramData });

    /// <summary>Creates a Steam client with the game installed in its main library. Returns the game folder.</summary>
    public string AddSteamGame()
    {
        var game = Path.Combine(SteamRoot, "steamapps", "common", "SovietRepublic");
        CreateGameFiles(game);
        Write(
            Path.Combine(SteamRoot, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + SteamRoot.Replace("\\", "\\\\") + "\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"784150\"\t\t\"1\"\n\t\t}\n\t}\n}\n");
        Write(
            Path.Combine(SteamRoot, "steamapps", "appmanifest_784150.acf"),
            "\"AppState\"\n{\n\t\"appid\"\t\t\"784150\"\n\t\"name\"\t\t\"Workers & Resources: Soviet Republic\"\n\t\"installdir\"\t\t\"SovietRepublic\"\n\t\"buildid\"\t\t\"15000000\"\n}\n");
        Write(
            Path.Combine(SteamRoot, "config", "loginusers.vdf"),
            "\"users\"\n{\n\t\"" + LocalSteamUser + "\"\n\t{\n\t\t\"AccountName\"\t\t\"player\"\n\t\t\"MostRecent\"\t\t\"1\"\n\t}\n}\n");
        Directory.CreateDirectory(SteamWorkshopContent);
        return game;
    }

    /// <summary>Creates a copy of the game in a plain folder (GOG, Epic or standalone layout).</summary>
    public string AddStandaloneGame(string name = "SovietRepublic")
    {
        var game = Path.Combine(Root, "games", name);
        CreateGameFiles(game);
        return game;
    }

    /// <summary>Registers a folder as the GOG copy.</summary>
    public void RegisterGog(string gameFolder) => Registry.Set(RegistryRoot.LocalMachine, GogKey, "path", gameFolder);

    /// <summary>Writes an Epic Games Launcher manifest pointing at a folder.</summary>
    public void RegisterEpic(string gameFolder) =>
        Write(
            Path.Combine(ProgramData, "Epic", "EpicGamesLauncher", "Data", "Manifests", "ABC123.item"),
            "{ \"FormatVersion\": 0, \"DisplayName\": \"Workers & Resources: Soviet Republic\", \"InstallLocation\": " + System.Text.Json.JsonSerializer.Serialize(gameFolder) + " }");

    /// <summary>Adds a Steam subscription: the mod folder plus its record in <c>appworkshop_784150.acf</c>.</summary>
    public string AddSubscription(ulong id, string title, DateTimeOffset updated, string type = "WORKSHOP_ITEMTYPE_BUILDING")
    {
        var folder = WriteMod(Path.Combine(SteamWorkshopContent, id.ToString()), id, title, type);
        var acf = Path.Combine(SteamRoot, "steamapps", "workshop", "appworkshop_784150.acf");
        _subscriptionTimes[id] = updated;
        var entries = new StringBuilder();
        foreach (var (item, time) in _subscriptionTimes.OrderBy(e => e.Key))
        {
            entries.Append("\t\t\"").Append(item).Append("\"\n\t\t{\n\t\t\t\"size\"\t\t\"1000\"\n\t\t\t\"timeupdated\"\t\t\"").Append(time.ToUnixTimeSeconds()).Append("\"\n\t\t\t\"manifest\"\t\t\"1\"\n\t\t}\n");
        }

        Write(acf, "\"AppWorkshop\"\n{\n\t\"appid\"\t\t\"784150\"\n\t\"WorkshopItemsInstalled\"\n\t{\n" + entries + "\t}\n}\n");
        return folder;
    }

    /// <summary>Writes a mod folder with a <c>workshopconfig.ini</c> and one object.</summary>
    public static string WriteMod(string folder, ulong id, string title, string type = "WORKSHOP_ITEMTYPE_BUILDING", ulong owner = 76561198165729857, string? objectName = null)
    {
        var obj = objectName ?? "object_" + id;
        var declaration = type switch
        {
            "WORKSHOP_ITEMTYPE_BUILDING" => "$OBJECT_BUILDING " + obj,
            "WORKSHOP_ITEMTYPE_VEHICLE" => "$OBJECT_VEHICLE " + obj,
            _ => "",
        };

        Write(
            Path.Combine(folder, "workshopconfig.ini"),
            string.Join("\r\n", [
                "$ITEM_ID " + id, "$OWNER_ID " + owner, "$ITEM_TYPE " + type, "$VISIBILITY 2", declaration,
                "$ITEM_NAME \"" + title + "\"", "$ITEM_DESC \"[b]" + title + "[/b] for the tests.\"", "$END", "",
            ]));

        if (declaration.Length > 0)
        {
            Write(Path.Combine(folder, obj, type.EndsWith("VEHICLE", StringComparison.Ordinal) ? "script.ini" : "building.ini"), "$NAME " + obj + "\n");
            Write(Path.Combine(folder, obj, "model.nmf"), new string('x', 2048));
        }
        else
        {
            Write(Path.Combine(folder, "content.txt"), "data");
        }

        return folder;
    }

    /// <summary>Writes a saved game that references the given Workshop objects.</summary>
    public static string WriteSave(string gameFolder, string name, params ulong[] workshopIds)
    {
        var folder = Path.Combine(gameFolder, "media_soviet", "save", name);
        Directory.CreateDirectory(folder);
        using (var stream = File.Create(Path.Combine(folder, "header.bin")))
        {
            stream.Write([0x01, 0x00, 0x00, 0x00, 0xFF, 0x10]);
            foreach (var id in workshopIds)
            {
                stream.Write(Encoding.ASCII.GetBytes($"workshop_subscribed/{id}/object_{id}"));
                stream.Write([0x00, 0x00, 0x07, 0x00]);
            }
        }

        return folder;
    }

    /// <summary>
    /// Creates a manager over this machine. Steam requests go to <see cref="Steam"/>, and SteamCMD
    /// is replaced by a fake that "downloads" the items <see cref="Steam"/> knows.
    /// </summary>
    public ModManagerService CreateManager()
    {
        var http = new HttpClient(Steam);
        var steamCmd = new SteamCmdClient(Paths.SteamCmd, http, Steam.RunSteamCmdAsync);

        // Pretend SteamCMD is already installed so nothing is fetched from the CDN.
        Write(steamCmd.ExecutablePath, "");
        return new ModManagerService(Paths, Locator, steamCmd, http);
    }

    /// <summary>True when the folder is a link (symbolic link or junction) rather than real files.</summary>
    public static bool IsLink(string path) => new DirectoryInfo(path).LinkTarget is not null;

    public static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    private static void CreateGameFiles(string game)
    {
        Write(Path.Combine(game, "SOVIET64.exe"), "MZ");
        Write(Path.Combine(game, "media_soviet", "sovietconfig.ini"), "$VERSION 1\n");
        Directory.CreateDirectory(Path.Combine(game, "media_soviet", "workshop_wip"));
        Directory.CreateDirectory(Path.Combine(game, "media_soviet", "save"));
    }

    public void Dispose()
    {
        Steam.Dispose();
        try
        {
            // Links must go first: deleting through one would empty the folder it points at.
            foreach (var entry in Directory.EnumerateDirectories(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
            {
                if (new DirectoryInfo(entry).LinkTarget is not null)
                {
                    Directory.Delete(entry);
                }
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder is not worth failing a test for.
        }
    }
}
