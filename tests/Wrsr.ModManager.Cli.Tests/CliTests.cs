using System.Text.Json;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Cli.Tests;

public sealed class CliTests : IDisposable
{
    private readonly CliHarness _cli = new();

    public void Dispose() => _cli.Dispose();

    private static ulong[] Ids(JsonElement array) => array.EnumerateArray().Select(e => e.GetProperty("id").GetUInt64()).ToArray();

    [Fact]
    public async Task Help_lists_the_commands()
    {
        var result = await _cli.RunAsync("--help");

        Assert.Equal(ExitCodes.Success, result.ExitCode);
        foreach (var command in new[] { "game", "list", "search", "info", "install", "update", "enable", "disable", "remove", "profile", "save", "doctor", "config", "steamcmd" })
        {
            Assert.Contains(command, result.Output);
        }

        Assert.DoesNotContain("docs", result.Output.Split("Commands:")[1]);
    }

    [Fact]
    public async Task A_mistyped_command_is_a_usage_error()
    {
        var result = await _cli.RunAsync("instal", "100");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("error:", result.Error);
        Assert.Contains("wrmm --help", result.Error);
    }

    [Fact]
    public async Task Without_a_game_the_exit_code_says_so()
    {
        using var empty = new CliHarness(withGame: false);

        var result = await empty.RunAsync("list");

        Assert.Equal(ExitCodes.NoGame, result.ExitCode);
        Assert.Contains("wrmm game use", result.Error);
    }

    [Fact]
    public async Task The_game_is_detected_selected_and_shown()
    {
        var detect = await _cli.RunAsync("game", "detect");
        var show = await _cli.RunAsync("game", "show", "--json");

        Assert.Equal(ExitCodes.Success, detect.ExitCode);
        Assert.Contains("GOG", detect.Output);
        Assert.Contains(_cli.GameFolder, detect.Output);
        Assert.Equal("gog", show.Json.GetProperty("game").GetProperty("platform").GetString());
        Assert.Equal(_cli.GameFolder, show.Json.GetProperty("game").GetProperty("path").GetString());
    }

    [Fact]
    public async Task A_wrong_game_folder_is_refused()
    {
        var result = await _cli.RunAsync("game", "use", _cli.Machine.Home);

        Assert.Equal(ExitCodes.Failed, result.ExitCode);
        Assert.Contains("does not look like a copy of the game", result.Error);
    }

    [Fact]
    public async Task The_game_option_applies_to_one_command_only()
    {
        var other = _cli.Machine.AddStandaloneGame("second copy");
        GameFixture.WriteMod(Path.Combine(other, "media_soviet", "workshop_wip", "5"), 5, "Only in the second copy");

        var overridden = await _cli.RunAsync("list", "--json", "--game", other);
        var normal = await _cli.RunAsync("list", "--json");

        Assert.Equal([5UL], Ids(overridden.Json.GetProperty("results")));
        Assert.Empty(Ids(normal.Json.GetProperty("results")));
    }

    [Fact]
    public async Task Installing_downloads_requirements_and_enables_them()
    {
        var result = await _cli.RunAsync("install", "https://steamcommunity.com/sharedfiles/filedetails/?id=100");

        Assert.Equal(ExitCodes.Success, result.ExitCode);
        Assert.Contains("Tram Depot", result.Output);
        Assert.Contains("Shared Textures (required)", result.Output);
        Assert.True(File.Exists(Path.Combine(_cli.Wip(100), "workshopconfig.ini")));
        Assert.True(File.Exists(Path.Combine(_cli.Wip(200), "workshopconfig.ini")));
    }

    [Fact]
    public async Task A_partly_failed_install_has_its_own_exit_code()
    {
        var mixed = await _cli.RunAsync("install", "300", "400", "--json");
        var allFailed = await _cli.RunAsync("install", "400", "555");

        Assert.Equal(ExitCodes.Partial, mixed.ExitCode);
        var statuses = mixed.Json.EnumerateArray().ToDictionary(e => e.GetProperty("id").GetUInt64(), e => e.GetProperty("status").GetString());
        Assert.Equal("installed", statuses[300]);
        Assert.Equal("failed", statuses[400]);
        Assert.Equal(ExitCodes.Failed, allFailed.ExitCode);
        Assert.Contains("steamcmd login", allFailed.Output);
        Assert.Contains("not found", allFailed.Output);
    }

    [Fact]
    public async Task A_dry_run_install_downloads_nothing()
    {
        var result = await _cli.RunAsync("install", "100", "--dry-run");

        Assert.Equal(ExitCodes.Success, result.ExitCode);
        Assert.Contains("Would be downloaded", result.Output);
        Assert.Contains("Shared Textures", result.Output);
        Assert.Empty(_cli.Steam.SteamCmdRuns);
        Assert.False(Directory.Exists(_cli.Wip(100)));
    }

    [Fact]
    public async Task Something_that_is_neither_an_item_nor_a_path_is_a_usage_error()
    {
        var result = await _cli.RunAsync("install", "tram depot");

        Assert.Equal(ExitCodes.Usage, result.ExitCode);
        Assert.Contains("not a Workshop id or URL", result.Error);
    }

    [Fact]
    public async Task A_local_folder_is_imported()
    {
        var folder = GameFixture.WriteMod(Path.Combine(_cli.Machine.Root, "downloads", "livery"), 0, "My Livery");

        var result = await _cli.RunAsync("install", folder);
        var list = await _cli.RunAsync("list", "--json");

        Assert.Equal(ExitCodes.Success, result.ExitCode);
        var mod = Assert.Single(list.Json.GetProperty("results").EnumerateArray());
        Assert.Equal("My Livery", mod.GetProperty("title").GetString());
        Assert.True(mod.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task The_list_can_be_filtered_and_is_sorted_by_name()
    {
        await _cli.RunAsync("install", "100", "300");
        await _cli.RunAsync("disable", "300");

        var all = await _cli.RunAsync("list");
        var vehicles = await _cli.RunAsync("list", "type:vehicle", "--json");
        var enabled = await _cli.RunAsync("ls", "is:enabled", "--json", "--facets");

        Assert.True(all.Output.IndexOf("Shared Textures", StringComparison.Ordinal) < all.Output.IndexOf("Tatra T3 Tram", StringComparison.Ordinal));
        Assert.True(all.Output.IndexOf("Tatra T3 Tram", StringComparison.Ordinal) < all.Output.IndexOf("Tram Depot", StringComparison.Ordinal));
        Assert.Contains("3 mod(s)", all.Output);
        Assert.Equal([300UL], Ids(vehicles.Json.GetProperty("results")));
        Assert.Equal([100UL, 200UL], Ids(enabled.Json.GetProperty("results")).Order());
        Assert.Equal(2, enabled.Json.GetProperty("facets").GetProperty("type").EnumerateArray().Single(v => v.GetProperty("value").GetString() == "building").GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Workshop_search_shows_results_and_remembers_the_query()
    {
        await _cli.RunAsync("install", "300");

        var text = await _cli.RunAsync("search", "tatra");
        var json = await _cli.RunAsync("search", "tram", "type:vehicle", "--json");
        var library = await _cli.RunAsync("search", "tatra", "--scope", "library", "--json");
        var everything = await _cli.RunAsync("search", "tatra", "--scope", "all", "--json");

        Assert.Contains("Tatra KT4 Tram", text.Output);
        Assert.Contains("not installed", text.Output);
        Assert.Equal([300UL, 310UL], Ids(json.Json.GetProperty("results")).Order());
        Assert.False(json.Json.GetProperty("paging").GetProperty("offline").GetBoolean());
        Assert.Equal([300UL], Ids(library.Json.GetProperty("results")));
        Assert.Equal([300UL, 310UL], Ids(everything.Json.GetProperty("results")).Order());
        Assert.Contains("tram type:vehicle", File.ReadAllText(_cli.Machine.Paths.SettingsFile));
    }

    [Fact]
    public async Task A_typo_still_finds_the_mod_and_says_what_was_searched()
    {
        await _cli.RunAsync("install", "300");

        var result = await _cli.RunAsync("list", "tarta");

        Assert.Contains("Tatra T3 Tram", result.Output);
        Assert.Contains("Showing results for", result.Output);
    }

    [Fact]
    public async Task Searching_offline_uses_what_was_seen_before()
    {
        await _cli.RunAsync("search");
        _cli.Steam.Offline = true;

        var result = await _cli.RunAsync("search", "depot");

        Assert.Equal(ExitCodes.Success, result.ExitCode);
        Assert.Contains("could not be reached", result.Output);
        Assert.Contains("Tram Depot", result.Output);
    }

    [Fact]
    public async Task Info_describes_installed_and_workshop_only_mods()
    {
        await _cli.RunAsync("install", "100", "--no-deps");

        var installed = await _cli.RunAsync("info", "depot", "--json");
        var remote = await _cli.RunAsync("info", "300");
        var unknown = await _cli.RunAsync("info", "987654");

        Assert.True(installed.Json.GetProperty("installed").GetBoolean());
        Assert.Equal("building", installed.Json.GetProperty("category").GetString());
        var requirement = Assert.Single(installed.Json.GetProperty("requires").EnumerateArray());
        Assert.Equal(200UL, requirement.GetProperty("id").GetUInt64());
        Assert.False(requirement.GetProperty("installed").GetBoolean());
        Assert.Contains("not installed", remote.Output);
        Assert.Contains("wrmm install 300", remote.Output);
        Assert.Equal(ExitCodes.Failed, unknown.ExitCode);
    }

    [Fact]
    public async Task Mods_are_toggled_by_id_or_title()
    {
        await _cli.RunAsync("install", "300", "310");

        var byTitle = await _cli.RunAsync("disable", "Tatra T3 Tram");
        var ambiguous = await _cli.RunAsync("disable", "tatra");
        var byId = await _cli.RunAsync("enable", "300", "--json");
        var nothing = await _cli.RunAsync("enable");

        Assert.Equal(ExitCodes.Success, byTitle.ExitCode);
        Assert.Contains("Disabled", byTitle.Output);
        Assert.Equal(ExitCodes.Failed, ambiguous.ExitCode);
        Assert.Contains("matches 2 mods", ambiguous.Error);
        Assert.Contains("310 (Tatra KT4 Tram)", ambiguous.Error);
        Assert.True(Assert.Single(byId.Json.EnumerateArray()).GetProperty("success").GetBoolean());
        Assert.True(Directory.Exists(_cli.Wip(300)));
        Assert.Equal(ExitCodes.Usage, nothing.ExitCode);
    }

    [Fact]
    public async Task Disable_all_and_dry_run()
    {
        await _cli.RunAsync("install", "300", "310");

        var preview = await _cli.RunAsync("disable", "--all", "--dry-run");
        Assert.Contains("Would disable 300", preview.Output);
        Assert.True(Directory.Exists(_cli.Wip(300)));

        await _cli.RunAsync("disable", "--all");
        Assert.False(Directory.Exists(_cli.Wip(300)));
        Assert.False(Directory.Exists(_cli.Wip(310)));
        Assert.Contains("Nothing to change", (await _cli.RunAsync("disable", "--all")).Output);
    }

    [Fact]
    public async Task Removing_needs_confirmation()
    {
        await _cli.RunAsync("install", "300");

        var refused = await _cli.RunAsync("remove", "300");
        Assert.Equal(ExitCodes.Usage, refused.ExitCode);
        Assert.Contains("--yes", refused.Error);
        Assert.True(Directory.Exists(_cli.Wip(300)));

        var removed = await _cli.RunAsync("remove", "300", "--yes");
        Assert.Equal(ExitCodes.Success, removed.ExitCode);
        Assert.False(Directory.Exists(_cli.Wip(300)));
        Assert.Empty(Ids((await _cli.RunAsync("list", "--json")).Json.GetProperty("results")));
    }

    [Fact]
    public async Task Updates_are_reported_and_applied()
    {
        await _cli.RunAsync("install", "300");
        Assert.Equal(ExitCodes.Success, (await _cli.RunAsync("update", "--check")).ExitCode);

        _cli.Steam[300].Updated = _cli.Steam[300].Updated.AddDays(7);
        var check = await _cli.RunAsync("update", "--check");
        Assert.Equal(ExitCodes.UpdatesAvailable, check.ExitCode);
        Assert.Contains("Tatra T3 Tram", check.Output);
        Assert.Contains("is:outdated", (await _cli.RunAsync("list", "is:outdated", "--json")).Json.GetProperty("query").GetString());

        var update = await _cli.RunAsync("update");
        Assert.Equal(ExitCodes.Success, update.ExitCode);
        Assert.Contains("updated", update.Output);
        Assert.Contains("Everything is up to date", (await _cli.RunAsync("update")).Output);
    }

    [Fact]
    public async Task Hand_copied_mods_are_adopted()
    {
        GameFixture.WriteMod(_cli.Wip(777), 777, "Hand copied");
        GameFixture.WriteMod(_cli.Wip(778), 778, "Another one");

        var list = await _cli.RunAsync("list", "origin:local", "--json");
        var adopt = await _cli.RunAsync("adopt", "--all");
        var after = await _cli.RunAsync("list", "origin:managed is:enabled", "--json");

        Assert.Equal(2, list.Json.GetProperty("total").GetInt32());
        Assert.Equal(ExitCodes.Success, adopt.ExitCode);
        Assert.Contains("Adopted Hand copied (777)", adopt.Output);
        Assert.Equal([777UL, 778UL], Ids(after.Json.GetProperty("results")).Order());
        Assert.True(GameFixture.IsLink(_cli.Wip(777)));
        Assert.Contains("nothing to adopt", (await _cli.RunAsync("adopt", "--all")).Output);
        Assert.Equal(ExitCodes.Failed, (await _cli.RunAsync("adopt", "../save")).ExitCode);
    }

    [Fact]
    public async Task Profiles_round_trip_through_the_commands()
    {
        await _cli.RunAsync("install", "100", "300");
        await _cli.RunAsync("profile", "save", "Everything", "-d", "all of it");
        await _cli.RunAsync("disable", "100", "200");
        await _cli.RunAsync("profile", "save", "Trams");

        var list = await _cli.RunAsync("profile", "list", "--json");
        Assert.Equal(["Everything", "Trams"], list.Json.EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(3, list.Json[0].GetProperty("mods").GetArrayLength());

        var preview = await _cli.RunAsync("profile", "apply", "Everything", "--dry-run");
        Assert.Contains("Would enable 100", preview.Output);
        Assert.False(Directory.Exists(_cli.Wip(100)));

        var apply = await _cli.RunAsync("profile", "apply", "Everything");
        Assert.Equal(ExitCodes.Success, apply.ExitCode);
        Assert.Contains("3 mod(s) enabled", apply.Output);
        Assert.True(Directory.Exists(_cli.Wip(100)));

        var file = Path.Combine(_cli.Machine.Root, "trams.json");
        Assert.Equal(ExitCodes.Success, (await _cli.RunAsync("profile", "export", "Trams", file)).ExitCode);
        Assert.Equal(ExitCodes.Usage, (await _cli.RunAsync("profile", "delete", "Trams")).ExitCode);
        Assert.Equal(ExitCodes.Success, (await _cli.RunAsync("profile", "delete", "Trams", "-y")).ExitCode);
        Assert.Equal(ExitCodes.Failed, (await _cli.RunAsync("profile", "apply", "Trams")).ExitCode);

        var import = await _cli.RunAsync("profile", "import", file);
        Assert.Contains("Imported profile Trams with 1 mod(s), 0 of them not in the library", import.Output);
        Assert.Contains("Tatra T3 Tram", (await _cli.RunAsync("profile", "show", "Trams")).Output);
    }

    [Fact]
    public async Task A_profile_is_marked_active_only_while_its_mods_are_what_is_enabled()
    {
        await _cli.RunAsync("install", "300", "310");
        await _cli.RunAsync("profile", "save", "Trams");

        static bool Active(CliResult list) => list.Json.EnumerateArray().Single().GetProperty("active").GetBoolean();
        Assert.True(Active(await _cli.RunAsync("profile", "list", "--json")));

        await _cli.RunAsync("disable", "310");
        Assert.False(Active(await _cli.RunAsync("profile", "list", "--json")));

        await _cli.RunAsync("profile", "apply", "Trams");
        Assert.True(Active(await _cli.RunAsync("profile", "list", "--json")));
    }

    [Fact]
    public async Task An_imported_profile_can_fetch_its_missing_mods()
    {
        var file = Path.Combine(_cli.Machine.Root, "shared.json");
        GameFixture.Write(file, """{ "Name": "From a friend", "Description": "", "EnabledMods": [300, 310], "CreatedUtc": "2026-01-01T00:00:00+00:00", "ModifiedUtc": "2026-01-01T00:00:00+00:00" }""");

        var import = await _cli.RunAsync("profile", "import", file, "--install");
        var apply = await _cli.RunAsync("profile", "apply", "From a friend");

        Assert.Equal(ExitCodes.Success, import.ExitCode);
        Assert.Contains("2 of them not in the library", import.Output);
        Assert.Equal(ExitCodes.Success, apply.ExitCode);
        Assert.True(Directory.Exists(_cli.Wip(300)));
        Assert.True(Directory.Exists(_cli.Wip(310)));
    }

    [Fact]
    public async Task Saves_show_what_they_need_and_can_fetch_it()
    {
        await _cli.RunAsync("install", "300");
        GameFixture.WriteSave(_cli.GameFolder, "Republic 1960", 300, 310);

        var list = await _cli.RunAsync("save", "list");
        var inspect = await _cli.RunAsync("save", "inspect", "republic 1960");
        var doctor = await _cli.RunAsync("doctor", "--json");

        Assert.Contains("1 missing", list.Output);
        Assert.Equal(ExitCodes.ProblemsFound, inspect.ExitCode);
        Assert.Contains("Tatra KT4 Tram", inspect.Output);
        Assert.Contains("missing", inspect.Output);
        Assert.Contains("object_310", inspect.Output);
        Assert.Contains(doctor.Json.EnumerateArray(), i => i.GetProperty("code").GetString() == "SAVE_MISSING_MODS");

        var fixedUp = await _cli.RunAsync("save", "inspect", "Republic 1960", "--install-missing");
        Assert.Equal(ExitCodes.Success, fixedUp.ExitCode);
        Assert.True(Directory.Exists(_cli.Wip(310)));
        Assert.Equal(ExitCodes.Failed, (await _cli.RunAsync("save", "inspect", "nope")).ExitCode);
    }

    [Fact]
    public async Task Doctor_reports_a_clean_bill_of_health_or_the_problems()
    {
        var clean = await _cli.RunAsync("doctor");
        Assert.Equal(ExitCodes.Success, clean.ExitCode);
        Assert.Contains("No problems found", clean.Output);

        await _cli.RunAsync("install", "100");
        await _cli.RunAsync("disable", "200");
        var result = await _cli.RunAsync("doctor");

        Assert.Contains("DISABLED_DEPENDENCY", result.Output);
        Assert.Contains("Fix:", result.Output);
    }

    [Fact]
    public async Task Settings_are_listed_read_and_validated()
    {
        Assert.Equal("link", (await _cli.RunAsync("config", "get", "deploy-mode")).Output.Trim());

        var set = await _cli.RunAsync("config", "set", "deploy-mode", "copy");
        Assert.Equal(ExitCodes.Success, set.ExitCode);
        Assert.Equal("copy", (await _cli.RunAsync("config", "get", "deploy-mode")).Output.Trim());

        await _cli.RunAsync("config", "set", "steam-api-key", "0123456789ABCDEF0123456789ABCDEF");
        var list = await _cli.RunAsync("config", "list");
        Assert.Contains("(set)", list.Output);
        Assert.DoesNotContain("0123456789ABCDEF", list.Output);
        Assert.DoesNotContain("0123456789ABCDEF", File.ReadAllText(_cli.Machine.Paths.SettingsFile));

        Assert.Equal(ExitCodes.Usage, (await _cli.RunAsync("config", "set", "deploy-mode", "teleport")).ExitCode);
        Assert.Equal(ExitCodes.Usage, (await _cli.RunAsync("config", "get", "no-such-setting")).ExitCode);
        Assert.Equal(_cli.Machine.Paths.Root, (await _cli.RunAsync("config", "path")).Output.Trim());
    }

    [Fact]
    public async Task Copy_mode_set_through_config_is_used_for_enabling()
    {
        await _cli.RunAsync("config", "set", "deploy-mode", "copy");
        await _cli.RunAsync("install", "300");

        Assert.False(GameFixture.IsLink(_cli.Wip(300)));
        Assert.True(File.Exists(Path.Combine(_cli.Wip(300), ".wrmm-managed")));
    }

    [Fact]
    public async Task Loose_packs_are_installed_listed_and_removed()
    {
        var pack = Path.Combine(_cli.Machine.Root, "downloads", "Better Sounds");
        GameFixture.Write(Path.Combine(pack, "sounds", "horn.wav"), "beep");
        GameFixture.Write(Path.Combine(pack, "sovietconfig.ini"), "modded");
        var original = Path.Combine(_cli.GameFolder, "media_soviet", "sovietconfig.ini");

        var preview = await _cli.RunAsync("pack", "install", pack, "--dry-run");
        Assert.Contains("replace", preview.Output);
        Assert.Contains("sounds/horn.wav", preview.Output);
        Assert.Equal("$VERSION 1\n", File.ReadAllText(original));

        Assert.Equal(ExitCodes.Success, (await _cli.RunAsync("pack", "install", pack)).ExitCode);
        Assert.Equal("modded", File.ReadAllText(original));
        Assert.Contains("Better Sounds", (await _cli.RunAsync("pack", "list")).Output);
        Assert.Contains("Loose-file pack", (await _cli.RunAsync("list", "type:loose-pack")).Output);

        Assert.Equal(ExitCodes.Success, (await _cli.RunAsync("pack", "remove", "better sounds", "--yes")).ExitCode);
        Assert.Equal("$VERSION 1\n", File.ReadAllText(original));
        Assert.Equal(ExitCodes.Failed, (await _cli.RunAsync("pack", "remove", "better sounds", "--yes")).ExitCode);
    }

    [Fact]
    public async Task Steamcmd_status_reports_the_account()
    {
        var status = await _cli.RunAsync("steamcmd", "status", "--json");
        await _cli.RunAsync("config", "set", "steamcmd-user", "player");
        var named = await _cli.RunAsync("steamcmd", "status");
        var anonymous = await _cli.RunAsync("steamcmd", "login", "anonymous");

        Assert.Equal("anonymous", status.Json.GetProperty("user").GetString());
        Assert.Contains("player", named.Output);
        Assert.Equal(ExitCodes.Success, anonymous.ExitCode);
        Assert.Equal("", (await _cli.RunAsync("config", "get", "steamcmd-user")).Output.Trim());
    }

    [Fact]
    public async Task Json_output_is_never_mixed_with_messages()
    {
        foreach (var args in new[]
                 {
                     new[] { "game", "detect", "--json" }, ["install", "300", "--json"], ["list", "--json"], ["search", "--json"],
                     ["info", "300", "--json"], ["update", "--check", "--json"], ["profile", "list", "--json"], ["save", "list", "--json"],
                     ["doctor", "--json"], ["config", "list", "--json"], ["pack", "list", "--json"], ["disable", "300", "--json"],
                 })
        {
            var result = await _cli.RunAsync(args);
            var ex = Record.Exception(() => JsonDocument.Parse(result.Output));
            Assert.True(ex is null, $"'{string.Join(' ', args)}' printed something that is not JSON:\n{result.Output}");
        }
    }
}

public sealed class DocumentationTests
{
    private static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "WrsrModManager.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }

    [Fact]
    public void The_command_reference_matches_the_commands()
    {
        var file = Path.Combine(RepositoryRoot(), "docs", "cli-reference.md");

        var expected = CliApp.GenerateReference().ReplaceLineEndings("\n");
        var actual = File.ReadAllText(file).ReplaceLineEndings("\n");

        Assert.True(expected == actual, "docs/cli-reference.md is out of date. Regenerate it with: dotnet run --project src/Wrsr.ModManager.Cli -- docs > docs/cli-reference.md");
    }

    [Fact]
    public void Every_command_and_exit_code_appears_in_the_reference()
    {
        var reference = CliApp.GenerateReference();

        foreach (var command in new[]
                 {
                     "wrmm game detect", "wrmm game use", "wrmm game show", "wrmm game launch", "wrmm list", "wrmm search", "wrmm info",
                     "wrmm install", "wrmm update", "wrmm enable", "wrmm disable", "wrmm remove", "wrmm adopt", "wrmm convert",
                     "wrmm profile list", "wrmm profile show", "wrmm profile save", "wrmm profile apply", "wrmm profile delete",
                     "wrmm profile export", "wrmm profile import", "wrmm save list", "wrmm save inspect", "wrmm pack list",
                     "wrmm pack install", "wrmm pack remove", "wrmm doctor", "wrmm config list", "wrmm config get", "wrmm config set",
                     "wrmm config path", "wrmm steamcmd status", "wrmm steamcmd setup", "wrmm steamcmd login",
                 })
        {
            Assert.Contains("`" + command + "`", reference);
        }

        Assert.All(ExitCodes.All, code => Assert.Contains($"| {code.Code} | {code.Meaning} |", reference));
        Assert.DoesNotContain("`wrmm docs`\n", reference);
    }

    [Fact]
    public void The_guide_mentions_every_top_level_command()
    {
        var guide = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "cli.md"));

        foreach (var command in new[] { "game", "list", "search", "info", "install", "update", "enable", "disable", "remove", "adopt", "convert", "profile", "save", "pack", "doctor", "config", "steamcmd" })
        {
            Assert.Contains("wrmm " + command, guide);
        }
    }
}
