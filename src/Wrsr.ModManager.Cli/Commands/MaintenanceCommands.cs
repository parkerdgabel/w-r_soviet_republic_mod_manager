using System.CommandLine;
using System.Diagnostics;
using System.Text;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Settings;

namespace Wrsr.ModManager.Cli;

public static partial class CliApp
{
    private static Command SaveCommand(CliContext context)
    {
        var save = new Command("save", "See which mods your saved games need.");

        var list = new Command("list", "List saved games with the number of mods each needs and how many are missing.");
        list.Aliases.Add("ls");
        list.Run(_ =>
        {
            context.RequireGame();
            var state = context.Manager.State;
            var rows = state.Saves.Select(s => new
            {
                save = s,
                missing = s.RequiredMods.Count(id => state.Mods.All(m => m.Id != id)),
                disabled = s.RequiredMods.Count(id => state.Mods.Any(m => m.Id == id) && !state.Mods.Any(m => m.Id == id && m.Enabled)),
            }).ToList();

            if (context.Json)
            {
                context.WriteJson(rows.Select(r => new { name = r.save.Name, path = r.save.Path, savedUtc = r.save.SavedUtc, mods = r.save.RequiredMods.Length, r.missing, r.disabled }));
                return ExitCodes.Success;
            }

            if (rows.Count == 0)
            {
                context.Info("No saved games were found.");
                return ExitCodes.Success;
            }

            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn("Save");
            table.AddColumn("Saved");
            table.AddColumn(new TableColumn("Mods").RightAligned());
            table.AddColumn("Status");
            foreach (var r in rows)
            {
                var status = r.missing > 0 ? $"[red]{r.missing} missing[/]" : r.disabled > 0 ? $"[yellow]{r.disabled} disabled[/]" : "[green]ready[/]";
                table.AddRow(Markup.Escape(r.save.Name), Render.Date(r.save.SavedUtc), r.save.RequiredMods.Length.ToString(), status);
            }

            context.Console.Write(table);
            return ExitCodes.Success;
        });

        var name = new Argument<string>("name") { Description = "Name of the save (its folder name)." };
        var installMissing = new Option<bool>("--install-missing") { Description = "Download the missing Workshop mods and enable everything the save needs." };
        var inspect = new Command("inspect", "List every mod a save needs and whether it is installed and enabled.");
        inspect.Arguments.Add(name);
        inspect.Options.Add(installMissing);
        inspect.Run(async parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            var wanted = parse.GetValue(name)!;
            var target = manager.State.Saves.FirstOrDefault(s => string.Equals(s.Name, wanted, StringComparison.OrdinalIgnoreCase))
                ?? throw new ModManagerException($"There is no save named '{wanted}'. Run 'wrmm save list'.");

            if (parse.GetValue(installMissing) && !context.DryRun)
            {
                var missingIds = target.RequiredMods.Where(id => manager.State.Mods.All(m => m.Id != id)).ToList();
                if (missingIds.Count > 0)
                {
                    WriteInstallResults(
                        new CliContext(() => manager, context.Console, context.CancellationToken) { Json = false },
                        await manager.InstallAsync(missingIds, enable: true, log: context.Log(), cancellationToken: context.CancellationToken).ConfigureAwait(false));
                }

                manager.SetEnabled(target.RequiredMods.Where(manager.Library.Contains), true);
            }
            else if (!context.Json)
            {
                // Titles of mods that are not installed are only known once Steam has been asked.
                try
                {
                    await manager.Catalog.GetItemsAsync(target.RequiredMods.Where(id => !ModManagerService.IsLocalId(id)), TimeSpan.FromDays(7), context.CancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is Services.Workshop.WorkshopException or HttpRequestException)
                {
                    // Offline: ids are shown instead of titles.
                }
            }

            var state = manager.State;
            var rows = target.RequiredMods.Select(id =>
            {
                var mod = state.Mods.Where(m => m.Id == id).OrderByDescending(m => m.Enabled).FirstOrDefault();
                return new
                {
                    id,
                    title = manager.TitleOf(id),
                    status = mod is null ? "missing" : mod.Enabled ? "enabled" : "disabled",
                    objects = target.References.Where(r => r.ModId == id && r.ObjectName.Length > 0).Select(r => r.ObjectName).Distinct().ToArray(),
                };
            }).ToList();
            var missing = rows.Count(r => r.status == "missing");

            if (context.Json)
            {
                context.WriteJson(new { name = target.Name, path = target.Path, savedUtc = target.SavedUtc, originalMapId = target.OriginalMapId, mods = rows });
            }
            else if (rows.Count == 0)
            {
                context.Info($"[bold]{Markup.Escape(target.Name)}[/] uses no mods.");
            }
            else
            {
                var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
                table.AddColumn("ID");
                table.AddColumn("Mod");
                table.AddColumn("Status");
                table.AddColumn("Objects used");
                foreach (var r in rows)
                {
                    var status = r.status switch { "missing" => "[red]missing[/]", "disabled" => "[yellow]disabled[/]", _ => "[green]enabled[/]" };
                    table.AddRow(r.id.ToString(), Markup.Escape(r.title), status, Markup.Escape(string.Join(", ", r.objects.Take(4)) + (r.objects.Length > 4 ? $", +{r.objects.Length - 4}" : "")));
                }

                context.Console.Write(table);
                if (missing > 0)
                {
                    context.Info($"[grey]'wrmm save inspect \"{Markup.Escape(target.Name)}\" --install-missing' downloads the {missing} missing mod(s).[/]");
                }
            }

            return missing > 0 ? ExitCodes.ProblemsFound : ExitCodes.Success;
        });

        save.Subcommands.Add(list);
        save.Subcommands.Add(inspect);
        return save;
    }

    private static Command PackCommand(CliContext context)
    {
        var pack = new Command(
            "pack",
            "Install loose-file packs that overlay media_soviet (textures, sounds, tweaks), with backups.");

        var list = new Command("list", "List the installed loose-file packs.");
        list.Aliases.Add("ls");
        list.Run(_ =>
        {
            var packs = context.Manager.Packs.List();
            if (context.Json)
            {
                context.WriteJson(packs.Select(p => new { name = p.Name, installedUtc = p.InstalledUtc, sizeBytes = p.SizeBytes, files = p.Files.Select(f => new { path = f.Path, replacedOriginal = f.ReplacedOriginal }) }));
                return ExitCodes.Success;
            }

            if (packs.Count == 0)
            {
                context.Info("No loose-file packs are installed.");
                return ExitCodes.Success;
            }

            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn("Name");
            table.AddColumn("Installed");
            table.AddColumn(new TableColumn("Files").RightAligned());
            table.AddColumn(new TableColumn("Replaced").RightAligned());
            table.AddColumn(new TableColumn("Size").RightAligned());
            foreach (var p in packs)
            {
                table.AddRow(Markup.Escape(p.Name), Render.Date(p.InstalledUtc), p.Files.Count.ToString(), p.Files.Count(f => f.ReplacedOriginal).ToString(), Text.FormatSize(p.SizeBytes));
            }

            context.Console.Write(table);
            return ExitCodes.Success;
        });

        var source = new Argument<string>("source") { Description = "A folder or .zip whose contents mirror media_soviet (a media_soviet folder inside it is found automatically)." };
        var packName = new Option<string?>("--name") { Description = "Name to list the pack under. Defaults to the folder or file name." };
        var install = new Command("install", "Copy a pack's files into the game, backing up every file it replaces.");
        install.Aliases.Add("add");
        install.Arguments.Add(source);
        install.Options.Add(packName);
        install.Run(parse =>
        {
            context.RequireGame();
            var installed = context.Manager.InstallPack(parse.GetValue(source)!, parse.GetValue(packName), context.DryRun);
            if (context.Json)
            {
                context.WriteJson(new { name = installed.Name, sizeBytes = installed.SizeBytes, dryRun = context.DryRun, files = installed.Files.Select(f => new { path = f.Path, replacedOriginal = f.ReplacedOriginal }) });
                return ExitCodes.Success;
            }

            if (context.DryRun || context.Verbose)
            {
                foreach (var file in installed.Files)
                {
                    context.Info($"  {(file.ReplacedOriginal ? "[yellow]replace[/]" : "[green]add    [/]")} {Markup.Escape(file.Path)}");
                }
            }

            context.Info($"{(context.DryRun ? "Would install" : "Installed")} [bold]{Markup.Escape(installed.Name)}[/]: {installed.Files.Count} file(s), {installed.Files.Count(f => f.ReplacedOriginal)} replacing game files.");
            return ExitCodes.Success;
        });

        var name = new Argument<string>("name") { Description = "Name of the pack, as shown by 'wrmm pack list'." };
        var remove = new Command("remove", "Remove a pack's files from the game and put back the files it replaced.");
        remove.Aliases.Add("rm");
        remove.Arguments.Add(name);
        remove.Run(parse =>
        {
            var game = context.RequireGame();
            var manager = context.Manager;
            var target = manager.Packs.List().FirstOrDefault(p => string.Equals(p.Name, parse.GetValue(name), StringComparison.OrdinalIgnoreCase))
                ?? throw new ModManagerException($"There is no pack named '{parse.GetValue(name)}'. Run 'wrmm pack list'.");

            if (!context.Confirm($"Remove the pack '{target.Name}' ({target.Files.Count} files)?"))
            {
                context.Info("Nothing was removed.");
                return ExitCodes.Success;
            }

            if (!context.DryRun)
            {
                manager.Packs.Uninstall(target.Name, game);
                manager.Refresh();
            }

            context.Info($"{(context.DryRun ? "Would remove" : "Removed")} [bold]{Markup.Escape(target.Name)}[/].");
            return ExitCodes.Success;
        });

        pack.Subcommands.Add(list);
        pack.Subcommands.Add(install);
        pack.Subcommands.Add(remove);
        return pack;
    }

    private static Command DoctorCommand(CliContext context)
    {
        var online = new Option<bool>("--online") { Description = "Ask Steam for current versions and requirements first, so outdated mods and missing requirements are found." };
        var doctor = new Command(
            "doctor",
            "Check for problems: duplicates, missing requirements, broken mods, saves that need missing mods.");
        doctor.Aliases.Add("check");
        doctor.Options.Add(online);
        doctor.Run(async parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            if (parse.GetValue(online))
            {
                var reached = await manager.RefreshMetadataAsync(TimeSpan.Zero, includeRequirements: true, context.CancellationToken).ConfigureAwait(false);
                if (!reached)
                {
                    context.Info("[yellow]Steam could not be reached; checking with what is known locally.[/]");
                }
            }

            var issues = manager.State.Issues;
            var errors = issues.Count(i => i.Severity == Severity.Error);

            if (context.Json)
            {
                context.WriteJson(issues.Select(i => new { code = i.Code, severity = i.Severity, title = i.Title, detail = i.Detail, fix = i.Fix, mods = i.ModIds }));
            }
            else if (issues.Count == 0)
            {
                context.Info($"[green]No problems found[/] in {manager.State.Mods.Count} mod(s) and {manager.State.Saves.Count} save(s).");
            }
            else
            {
                foreach (var issue in issues)
                {
                    context.Info($"{Render.SeverityMarkup(issue.Severity)} [bold]{Markup.Escape(issue.Title)}[/] [grey]{Markup.Escape(issue.Code)}[/]");
                    context.Info("  " + Markup.Escape(issue.Detail));
                    if (issue.Fix.Length > 0)
                    {
                        context.Info("  [grey]Fix:[/] " + Markup.Escape(issue.Fix));
                    }
                }

                context.Info($"\n{errors} error(s), {issues.Count(i => i.Severity == Severity.Warning)} warning(s), {issues.Count(i => i.Severity == Severity.Info)} note(s).");
            }

            return errors > 0 ? ExitCodes.ProblemsFound : ExitCodes.Success;
        });
        return doctor;
    }

    /// <summary>The settings <c>wrmm config</c> can read and write.</summary>
    internal static IReadOnlyList<(string Key, string Help, Func<AppSettings, string> Get, Action<AppSettings, string> Set)> ConfigKeys { get; } =
    [
        ("library-path", "Folder that holds managed mods. Empty = the default inside the data folder.",
            s => s.LibraryPath, (s, v) => s.LibraryPath = v.Length == 0 ? "" : Path.GetFullPath(v)),
        ("deploy-mode", "How enabled mods reach the game: link (no extra disk space) or copy (for drives that cannot hold links).",
            s => s.DeployMode.ToString().ToLowerInvariant(), (s, v) => s.DeployMode = ParseEnum<DeployMode>(v, "link, copy")),
        ("owner-id-policy", "$OWNER_ID written into enabled mods: keep (as published), localsteamuser (your SteamID) or custom.",
            s => s.OwnerIdPolicy.ToString().ToLowerInvariant(), (s, v) => s.OwnerIdPolicy = ParseEnum<OwnerIdPolicy>(v.Replace("-", ""), "keep, localsteamuser, custom")),
        ("custom-owner-id", "SteamID64 used when owner-id-policy is custom.",
            s => s.CustomOwnerId.ToString(), (s, v) => s.CustomOwnerId = ulong.TryParse(v, out var id) ? id : throw new UsageException("custom-owner-id must be a number (a SteamID64).")),
        ("steam-api-key", "Optional Steam Web API key; enables the faster keyed catalogue queries. Stored encrypted on Windows. Empty clears it.",
            s => SettingsStore.GetSteamApiKey(s).Length > 0 ? "(set)" : "", SettingsStore.SetSteamApiKey),
        ("steamcmd-user", "Steam account SteamCMD signs in with. Empty = anonymous. Sign in once with 'wrmm steamcmd login'.",
            s => s.SteamCmdUser, (s, v) => s.SteamCmdUser = v),
        ("check-updates-on-start", "Whether the desktop app checks for mod updates when it starts: true or false.",
            s => s.CheckUpdatesOnStart ? "true" : "false", (s, v) => s.CheckUpdatesOnStart = bool.TryParse(v, out var b) ? b : throw new UsageException("check-updates-on-start must be true or false.")),
        ("theme", "Desktop app theme: system, light or dark.",
            s => s.Theme, (s, v) => s.Theme = v.ToLowerInvariant() is "system" or "light" or "dark" ? v.ToLowerInvariant() : throw new UsageException("theme must be system, light or dark.")),
    ];

    private static T ParseEnum<T>(string value, string allowed)
        where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
            ? parsed
            : throw new UsageException($"'{value}' is not valid here. Use one of: {allowed}.");

    private static Command ConfigCommand(CliContext context)
    {
        var config = new Command("config", "Read and change settings. The game folder is set with 'wrmm game use'.");
        var key = new Argument<string>("key") { Description = "Setting name: " + string.Join(", ", ConfigKeys.Select(k => k.Key)) + "." };
        key.CompletionSources.Add(ConfigKeys.Select(k => k.Key).ToArray());

        (string Key, string Help, Func<AppSettings, string> Get, Action<AppSettings, string> Set) Find(string name) =>
            ConfigKeys.FirstOrDefault(k => string.Equals(k.Key, name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } found
                ? found
                : throw new UsageException($"'{name}' is not a setting. Settings: {string.Join(", ", ConfigKeys.Select(k => k.Key))}.");

        var list = new Command("list", "Show every setting with its value and what it does.");
        list.Aliases.Add("ls");
        list.Run(_ =>
        {
            var settings = context.Manager.Settings;
            if (context.Json)
            {
                context.WriteJson(ConfigKeys.ToDictionary(k => k.Key, k => k.Get(settings)));
                return ExitCodes.Success;
            }

            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn("Setting");
            table.AddColumn("Value");
            table.AddColumn("Meaning");
            foreach (var k in ConfigKeys)
            {
                table.AddRow(k.Key, Markup.Escape(k.Get(settings) is { Length: > 0 } v ? v : "–"), Markup.Escape(k.Help));
            }

            context.Console.Write(table);
            return ExitCodes.Success;
        });

        var get = new Command("get", "Print one setting.");
        get.Arguments.Add(key);
        get.Run(parse =>
        {
            var found = Find(parse.GetValue(key)!);
            var value = found.Get(context.Manager.Settings);
            if (context.Json)
            {
                context.WriteJson(new Dictionary<string, string> { [found.Key] = value });
            }
            else
            {
                context.Plain(value);
            }

            return ExitCodes.Success;
        });

        var value = new Argument<string>("value") { Description = "The new value. Use \"\" to clear a setting." };
        var set = new Command("set", "Change one setting.");
        set.Arguments.Add(key);
        set.Arguments.Add(value);
        set.Run(parse =>
        {
            var found = Find(parse.GetValue(key)!);
            var manager = context.Manager;
            found.Set(manager.Settings, (parse.GetValue(value) ?? "").Trim());
            if (!context.DryRun)
            {
                manager.SaveSettings();
            }

            context.Info($"{found.Key} = {Markup.Escape(found.Get(manager.Settings) is { Length: > 0 } v ? v : "(empty)")}");
            if (context.Json)
            {
                context.WriteJson(new Dictionary<string, string> { [found.Key] = found.Get(manager.Settings) });
            }

            return ExitCodes.Success;
        });

        var path = new Command("path", "Print the folder where settings, profiles, the mod library and the Workshop cache are kept.");
        path.Run(_ =>
        {
            var paths = context.Manager.Paths;
            if (context.Json)
            {
                context.WriteJson(new { root = paths.Root, settings = paths.SettingsFile, library = context.Manager.Library.RootPath, profiles = paths.Profiles, cache = paths.Cache, steamcmd = paths.SteamCmd });
            }
            else
            {
                context.Plain(paths.Root);
            }

            return ExitCodes.Success;
        });

        config.Subcommands.Add(list);
        config.Subcommands.Add(get);
        config.Subcommands.Add(set);
        config.Subcommands.Add(path);
        return config;
    }

    private static Command SteamCmdCommand(CliContext context)
    {
        var steamcmd = new Command(
            "steamcmd",
            "Set up SteamCMD, Valve's download tool that fetches Workshop items for non-Steam copies.");

        var status = new Command("status", "Show whether SteamCMD is installed and which account it uses.");
        status.Run(_ =>
        {
            var manager = context.Manager;
            var user = manager.Settings.SteamCmdUser;
            if (context.Json)
            {
                context.WriteJson(new { installed = manager.SteamCmd.IsInstalled, path = manager.SteamCmd.ExecutablePath, user = user.Length > 0 ? user : "anonymous" });
                return ExitCodes.Success;
            }

            context.Info(manager.SteamCmd.IsInstalled
                ? $"SteamCMD is installed in {Markup.Escape(Path.GetDirectoryName(manager.SteamCmd.ExecutablePath)!)}."
                : "SteamCMD is not installed yet. It is downloaded from Valve the first time a mod is installed, or now with 'wrmm steamcmd setup'.");
            context.Info($"Downloads sign in as: [bold]{Markup.Escape(user.Length > 0 ? user : "anonymous")}[/].");
            return ExitCodes.Success;
        });

        var setup = new Command("setup", "Download SteamCMD from Valve into the manager's data folder.");
        setup.Run(async _ =>
        {
            var manager = context.Manager;
            if (context.DryRun)
            {
                context.Info(manager.SteamCmd.IsInstalled ? "SteamCMD is already installed." : "Would download SteamCMD from Valve.");
                return ExitCodes.Success;
            }

            try
            {
                await manager.SteamCmd.EnsureInstalledAsync(context.Log(), context.CancellationToken).ConfigureAwait(false);
            }
            catch (Services.Workshop.WorkshopException ex)
            {
                throw new ModManagerException(ex.Message, ex);
            }

            context.Info($"SteamCMD is ready in {Markup.Escape(Path.GetDirectoryName(manager.SteamCmd.ExecutablePath)!)}.");
            return ExitCodes.Success;
        });

        var account = new Argument<string>("account") { Description = "Your Steam account name (not the display name). Use 'anonymous' to go back to anonymous downloads." };
        var login = new Command(
            "login",
            "Sign SteamCMD in with a Steam account. SteamCMD asks for the password itself; wrmm never sees it.");
        login.Arguments.Add(account);
        login.Run(async parse =>
        {
            var manager = context.Manager;
            var user = parse.GetValue(account)!.Trim();
            if (string.Equals(user, "anonymous", StringComparison.OrdinalIgnoreCase))
            {
                manager.Settings.SteamCmdUser = "";
                manager.SaveSettings();
                context.Info("Downloads will sign in anonymously.");
                return ExitCodes.Success;
            }

            if (context.DryRun)
            {
                context.Info($"Would start SteamCMD to sign in as {Markup.Escape(user)}.");
                return ExitCodes.Success;
            }

            try
            {
                await manager.SteamCmd.EnsureInstalledAsync(context.Log(), context.CancellationToken).ConfigureAwait(false);
            }
            catch (Services.Workshop.WorkshopException ex)
            {
                throw new ModManagerException(ex.Message, ex);
            }

            context.Info("[grey]SteamCMD will now ask for your password and Steam Guard code.[/]");
            int exit;
            try
            {
                using var process = Process.Start(manager.SteamCmd.CreateLoginCommand(user))
                    ?? throw new ModManagerException("SteamCMD could not be started.");
                await process.WaitForExitAsync(context.CancellationToken).ConfigureAwait(false);
                exit = process.ExitCode;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new ModManagerException($"SteamCMD could not be started: {ex.Message}", ex);
            }

            if (exit != 0)
            {
                throw new ModManagerException($"SteamCMD reported a failed sign-in (exit code {exit}). The account was not saved.");
            }

            manager.Settings.SteamCmdUser = user;
            manager.SaveSettings();
            context.Info($"Signed in. Downloads will use the account [bold]{Markup.Escape(user)}[/].");
            return ExitCodes.Success;
        });

        steamcmd.Subcommands.Add(status);
        steamcmd.Subcommands.Add(setup);
        steamcmd.Subcommands.Add(login);
        return steamcmd;
    }

    private static Command DocsCommand(CliContext context)
    {
        var docs = new Command("docs", "Print the command reference as Markdown (this is how docs/cli-reference.md is generated).") { Hidden = true };
        docs.Run(_ =>
        {
            context.Console.Profile.Out.Writer.Write(GenerateReference());
            return ExitCodes.Success;
        });
        return docs;
    }

    /// <summary>The complete command reference in Markdown, generated from the command tree so it cannot go stale.</summary>
    public static string GenerateReference()
    {
        var root = BuildRootCommand(new CliContext(() => throw new InvalidOperationException(), AnsiConsole.Console, CancellationToken.None));
        var text = new StringBuilder();
        text.Append("# `wrmm` command reference\n\n");
        text.Append("<!-- Generated by `wrmm docs`. Do not edit by hand: change the command definitions and regenerate. -->\n\n");
        text.Append("For a guided introduction see [cli.md](cli.md).\n\n");
        text.Append("## Global options\n\nThese work with every command.\n\n| Option | Meaning |\n|---|---|\n");
        foreach (var option in root.Options.Where(o => o.Recursive && o is not System.CommandLine.Help.HelpOption))
        {
            text.Append("| ").Append(OptionSyntax(option)).Append(" | ").Append(option.Description).Append(" |\n");
        }

        text.Append("| `--help`, `-h`, `-?` | Explain a command and its options, for example `wrmm install --help`. |\n");
        text.Append("| `--version` | Print the version of wrmm (top level only). |\n");

        text.Append("\n## Exit codes\n\n| Code | Meaning |\n|---|---|\n");
        foreach (var (code, meaning) in ExitCodes.All)
        {
            text.Append("| ").Append(code).Append(" | ").Append(meaning).Append(" |\n");
        }

        text.Append("\n## Commands\n\n");
        foreach (var command in root.Subcommands.Where(c => !c.Hidden))
        {
            AppendCommand(text, command, "wrmm");
        }

        return text.ToString();
    }

    private static void AppendCommand(StringBuilder text, Command command, string parent)
    {
        var path = parent + " " + command.Name;
        if (command.Subcommands.Count > 0)
        {
            text.Append("### `").Append(path).Append("`\n\n").Append(command.Description).Append("\n\n");
            foreach (var sub in command.Subcommands.Where(c => !c.Hidden))
            {
                AppendCommand(text, sub, path);
            }

            return;
        }

        var usage = path + string.Concat(command.Arguments.Select(a =>
            " " + (a.Arity.MinimumNumberOfValues == 0 ? "[" : "<") + a.Name + (a.Arity.MaximumNumberOfValues > 1 ? "..." : "") + (a.Arity.MinimumNumberOfValues == 0 ? "]" : ">")));
        var own = command.Options.Where(o => !o.Recursive && !o.Hidden).ToList();
        if (own.Count > 0)
        {
            usage += " [options]";
        }

        text.Append(parent == "wrmm" ? "### `" : "#### `").Append(path).Append("`\n\n");
        text.Append(command.Description).Append("\n\n```\n").Append(usage).Append("\n```\n\n");
        if (command.Aliases.Count > 0)
        {
            text.Append("Also available as: ").Append(string.Join(", ", command.Aliases.Order().Select(a => "`" + a + "`"))).Append(".\n\n");
        }

        if (command.Arguments.Count > 0 || own.Count > 0)
        {
            text.Append("| Argument or option | Meaning |\n|---|---|\n");
            foreach (var argument in command.Arguments)
            {
                text.Append("| `<").Append(argument.Name).Append(">` | ").Append(argument.Description).Append(" |\n");
            }

            foreach (var option in own)
            {
                text.Append("| ").Append(OptionSyntax(option)).Append(" | ").Append(option.Description).Append(" |\n");
            }

            text.Append('\n');
        }
    }

    private static string OptionSyntax(Option option)
    {
        var names = new[] { option.Name }.Concat(option.Aliases.Order()).Select(n => "`" + n + "`");
        var value = option.ValueType == typeof(bool) ? "" : " `<" + (option.HelpName ?? ValueName(option.ValueType)) + ">`";
        return string.Join(", ", names) + value;
    }

    private static string ValueName(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsEnum ? string.Join("\\|", Enum.GetNames(type).Select(n => n.ToLowerInvariant())) : type == typeof(int) ? "number" : "text";
    }
}
