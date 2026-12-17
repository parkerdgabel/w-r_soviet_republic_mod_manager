using System.CommandLine;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.Cli;

public static partial class CliApp
{
    private static Command ProfileCommand(CliContext context)
    {
        var profile = new Command("profile", "Save sets of enabled mods under a name and switch between them.");
        var name = new Argument<string>("name") { Description = "The profile's name." };

        var list = new Command("list", "List the saved profiles.");
        list.Aliases.Add("ls");
        list.Run(_ =>
        {
            var manager = context.Manager;

            // Which profile is active depends on what is enabled, so the game's folders are read
            // when a game is known. Without one the profiles are still listed, none marked.
            if (!string.IsNullOrWhiteSpace(context.GameOverride) || manager.Game is not null)
            {
                context.RequireGame();
            }

            var profiles = manager.Profiles.List();
            if (context.Json)
            {
                context.WriteJson(profiles.Select(p => ProfileJson(p, manager)));
                return ExitCodes.Success;
            }

            if (profiles.Count == 0)
            {
                context.Info("No profiles yet. 'wrmm profile save <name>' stores the mods that are enabled right now.");
                return ExitCodes.Success;
            }

            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn("");
            table.AddColumn("Name");
            table.AddColumn(new TableColumn("Mods").RightAligned());
            table.AddColumn("Changed");
            table.AddColumn("Description");
            foreach (var p in profiles)
            {
                table.AddRow(
                    manager.IsActiveProfile(p) ? "[green]●[/]" : "", Markup.Escape(p.Name), p.EnabledMods.Length.ToString(),
                    Render.Date(p.ModifiedUtc), Markup.Escape(p.Description));
            }

            context.Console.Write(table);
            return ExitCodes.Success;
        });

        var show = new Command("show", "Show the mods in a profile and whether each is still in the library.");
        show.Arguments.Add(name);
        show.Run(parse =>
        {
            if (context.GameOverride is not null || context.Manager.Game is not null)
            {
                context.RequireGame();
            }

            var manager = context.Manager;
            var p = FindProfile(manager, parse.GetValue(name)!);
            if (context.Json)
            {
                context.WriteJson(ProfileJson(p, manager));
                return ExitCodes.Success;
            }

            context.Info($"[bold]{Markup.Escape(p.Name)}[/] – {p.EnabledMods.Length} mod(s){(p.Description.Length > 0 ? ": " + Markup.Escape(p.Description) : "")}");
            foreach (var id in p.EnabledMods)
            {
                context.Info($"  {id}  {Markup.Escape(manager.TitleOf(id))}{(manager.Library.Contains(id) ? "" : "  [red]not in the library[/]")}");
            }

            return ExitCodes.Success;
        });

        var description = new Option<string>("--description", "-d") { Description = "A note shown next to the profile.", DefaultValueFactory = _ => "" };
        var save = new Command("save", "Store the currently enabled mods as a profile, replacing one with the same name.");
        save.Aliases.Add("create");
        save.Arguments.Add(name);
        save.Options.Add(description);
        save.Run(parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            if (context.DryRun)
            {
                context.Info($"Would save {manager.EnabledMods().Count} enabled mod(s) as '{Markup.Escape(parse.GetValue(name)!)}'.");
                return ExitCodes.Success;
            }

            var p = manager.SaveCurrentAsProfile(parse.GetValue(name)!, parse.GetValue(description) ?? "");
            manager.Settings.ActiveProfile = p.Name;
            manager.SaveSettings();
            if (context.Json)
            {
                context.WriteJson(ProfileJson(p, manager));
            }

            context.Info($"Saved profile [bold]{Markup.Escape(p.Name)}[/] with {p.EnabledMods.Length} mod(s).");
            return ExitCodes.Success;
        });

        var apply = new Command("apply", "Enable exactly the mods of a profile and disable every other managed mod.");
        apply.Aliases.Add("use");
        apply.Arguments.Add(name);
        apply.Run(parse =>
        {
            context.RequireGame();
            var outcomes = context.Manager.ApplyProfile(parse.GetValue(name)!, context.DryRun);
            var code = WriteOutcomes(context, outcomes);
            if (!context.DryRun)
            {
                context.Info($"Profile [bold]{Markup.Escape(parse.GetValue(name)!)}[/] is active: {context.Manager.EnabledMods().Count} mod(s) enabled.");
            }

            return code;
        });

        var delete = new Command("delete", "Delete a profile. The mods themselves are not touched.");
        delete.Aliases.Add("rm");
        delete.Arguments.Add(name);
        delete.Run(parse =>
        {
            var manager = context.Manager;
            var p = FindProfile(manager, parse.GetValue(name)!);
            if (!context.Confirm($"Delete the profile '{p.Name}'?"))
            {
                context.Info("Nothing was deleted.");
                return ExitCodes.Success;
            }

            if (!context.DryRun)
            {
                manager.Profiles.Delete(p.Name);
            }

            context.Info($"{(context.DryRun ? "Would delete" : "Deleted")} profile [bold]{Markup.Escape(p.Name)}[/].");
            return ExitCodes.Success;
        });

        var file = new Argument<string>("file") { Description = "Path of the profile file." };
        var export = new Command("export", "Write a profile to a file that can be shared with other players.");
        export.Arguments.Add(name);
        export.Arguments.Add(file);
        export.Run(parse =>
        {
            var manager = context.Manager;
            var p = FindProfile(manager, parse.GetValue(name)!);
            if (!context.DryRun)
            {
                manager.Profiles.Export(p, parse.GetValue(file)!);
            }

            context.Info($"{(context.DryRun ? "Would write" : "Wrote")} [bold]{Markup.Escape(p.Name)}[/] to {Markup.Escape(Path.GetFullPath(parse.GetValue(file)!))}.");
            return ExitCodes.Success;
        });

        var install = new Option<bool>("--install") { Description = "Also download the profile's Workshop mods that are not in the library yet." };
        var import = new Command("import", "Add a profile from a file. With --install, its missing Workshop mods are downloaded too.");
        import.Arguments.Add(file);
        import.Options.Add(install);
        import.Run(async parse =>
        {
            var manager = context.Manager;
            Profile p;
            try
            {
                p = manager.Profiles.Import(parse.GetValue(file)!);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException)
            {
                throw new ModManagerException($"'{parse.GetValue(file)}' is not a profile file: {ex.Message}", ex);
            }

            var missing = p.EnabledMods.Where(id => !manager.Library.Contains(id)).ToList();
            context.Info($"Imported profile [bold]{Markup.Escape(p.Name)}[/] with {p.EnabledMods.Length} mod(s), {missing.Count} of them not in the library.");

            if (missing.Count > 0 && parse.GetValue(install) && !context.DryRun)
            {
                var results = await manager.InstallAsync(missing.Where(id => !ModManagerService.IsLocalId(id)), enable: false, log: context.Log(), cancellationToken: context.CancellationToken).ConfigureAwait(false);
                return WriteInstallResults(context, results);
            }

            if (context.Json)
            {
                context.WriteJson(ProfileJson(p, manager));
            }
            else if (missing.Count > 0)
            {
                context.Info("[grey]Run the import again with --install to download them, then 'wrmm profile apply'.[/]");
            }

            return ExitCodes.Success;
        });

        profile.Subcommands.Add(list);
        profile.Subcommands.Add(show);
        profile.Subcommands.Add(save);
        profile.Subcommands.Add(apply);
        profile.Subcommands.Add(delete);
        profile.Subcommands.Add(export);
        profile.Subcommands.Add(import);
        return profile;
    }

    private static Profile FindProfile(ModManagerService manager, string name) =>
        manager.Profiles.Find(name)
        ?? throw new ModManagerException(
            $"There is no profile named '{name}'."
            + (manager.Profiles.List() is { Count: > 0 } all ? " Profiles: " + string.Join(", ", all.Select(p => p.Name)) + "." : ""));

    private static object ProfileJson(Profile p, ModManagerService manager) => new
    {
        name = p.Name,
        description = p.Description,
        active = manager.IsActiveProfile(p),
        createdUtc = p.CreatedUtc,
        modifiedUtc = p.ModifiedUtc,
        mods = p.EnabledMods.Select(id => new { id, title = manager.TitleOf(id), inLibrary = manager.Library.Contains(id) }),
    };
}
