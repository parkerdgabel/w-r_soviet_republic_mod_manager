using System.CommandLine;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Library;
using Wrsr.ModManager.Services.Workshop;

namespace Wrsr.ModManager.Cli;

public static partial class CliApp
{
    private static Command InstallCommand(CliContext context)
    {
        var items = new Argument<string[]>("item")
        {
            Description = "What to install: a Workshop item or collection id, a Workshop URL, a mod folder, or a .zip archive. Several can be given.",
            Arity = ArgumentArity.OneOrMore,
        };
        var noEnable = new Option<bool>("--no-enable") { Description = "Add the mods to the library without enabling them." };
        var noDeps = new Option<bool>("--no-deps") { Description = "Do not install the items a Workshop item requires." };
        var force = new Option<bool>("--force") { Description = "Download again even when the library copy is current." };

        var install = new Command(
            "install",
            "Download Workshop items and what they require, or import a folder or .zip, then enable them.");
        install.Aliases.Add("add");
        install.Arguments.Add(items);
        install.Options.Add(noEnable);
        install.Options.Add(noDeps);
        install.Options.Add(force);
        install.Run(async parse =>
        {
            var manager = context.Manager;
            if (context.GameOverride is not null || manager.Game is not null || !parse.GetValue(noEnable))
            {
                context.RequireGame();
            }

            var ids = new List<ulong>();
            var local = new List<string>();
            foreach (var reference in parse.GetValue(items)!)
            {
                if (WorkshopCatalog.TryParseItemReference(reference, out var id))
                {
                    ids.Add(id);
                }
                else if (Directory.Exists(reference) || File.Exists(reference))
                {
                    local.Add(reference);
                }
                else
                {
                    throw new UsageException($"'{reference}' is not a Workshop id or URL, and no such file or folder exists.");
                }
            }

            var results = new List<InstallResult>();
            var enable = !parse.GetValue(noEnable);

            if (context.DryRun)
            {
                results.AddRange(local.Select(path => new InstallResult(0, Path.GetFileName(path.TrimEnd('/', '\\')), InstallStatus.Installed, "Would be imported into the library.", true)));
                if (ids.Count > 0)
                {
                    var expanded = await manager.Catalog.ExpandCollectionsAsync(ids, context.CancellationToken).ConfigureAwait(false);
                    var unknown = new List<ulong>();
                    var resolved = parse.GetValue(noDeps)
                        ? await manager.Catalog.GetItemsAsync(expanded, TimeSpan.Zero, context.CancellationToken).ConfigureAwait(false)
                        : await manager.Catalog.ResolveWithRequirementsAsync(expanded, unknown, context.CancellationToken).ConfigureAwait(false);
                    results.AddRange(resolved.Select(i => new InstallResult(
                        i.Id, i.Title,
                        manager.Library.Contains(i.Id) && !parse.GetValue(force) ? InstallStatus.UpToDate : InstallStatus.Installed,
                        manager.Library.Contains(i.Id) && !parse.GetValue(force) ? "Already in the library." : $"Would be downloaded ({Text.FormatSize(i.FileSizeBytes)}).",
                        expanded.Contains(i.Id))));
                    results.AddRange(expanded.Except(resolved.Select(i => i.Id)).Select(i => new InstallResult(i, i.ToString(), InstallStatus.NotFound, "There is no visible Workshop item with this id.", true)));
                }
            }
            else
            {
                foreach (var path in local)
                {
                    var id = manager.ImportLocal(path, enable);
                    results.Add(new InstallResult(id, manager.TitleOf(id), InstallStatus.Installed, "Imported into the library.", true));
                }

                if (ids.Count > 0)
                {
                    results.AddRange(await manager.InstallAsync(ids, enable, !parse.GetValue(noDeps), parse.GetValue(force), context.Log(), context.CancellationToken).ConfigureAwait(false));
                }
            }

            return WriteInstallResults(context, results);
        });
        return install;
    }

    private static Command UpdateCommand(CliContext context)
    {
        var mods = new Argument<string[]>("mod") { Description = "Mods to update (id, URL or title). All outdated mods when omitted.", Arity = ArgumentArity.ZeroOrMore };
        var check = new Option<bool>("--check") { Description = "Only report which mods have a newer version; exit code 6 when there are any." };

        var update = new Command("update", "Check the Workshop for newer versions of installed mods and download them.");
        update.Aliases.Add("upgrade");
        update.Arguments.Add(mods);
        update.Options.Add(check);
        update.Run(async parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            var wanted = (parse.GetValue(mods) ?? []).Select(m => context.ResolveInstalled(m).Id).ToList();

            if (parse.GetValue(check) || context.DryRun)
            {
                var updates = (await manager.CheckUpdatesAsync(context.CancellationToken).ConfigureAwait(false))
                    .Where(u => wanted.Count == 0 || wanted.Contains(u.Id))
                    .ToList();

                if (context.Json)
                {
                    context.WriteJson(updates.Select(u => new { id = u.Id, title = u.Title, origin = u.Origin, installedUtc = u.InstalledUtc, availableUtc = u.AvailableUtc }));
                }
                else if (updates.Count == 0)
                {
                    context.Info("[green]Everything is up to date.[/]");
                }
                else
                {
                    var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
                    table.AddColumn("ID");
                    table.AddColumn("Title");
                    table.AddColumn("Installed");
                    table.AddColumn("Available");
                    table.AddColumn("Updated by");
                    foreach (var u in updates)
                    {
                        table.AddRow(
                            u.Id.ToString(), Markup.Escape(u.Title), Render.Date(u.InstalledUtc), Render.Date(u.AvailableUtc),
                            u.Origin == ModOrigin.Managed ? "wrmm update" : u.Origin == ModOrigin.SteamSubscribed ? "Steam" : "adopt first");
                    }

                    context.Console.Write(table);
                }

                return updates.Count > 0 && parse.GetValue(check) ? ExitCodes.UpdatesAvailable : ExitCodes.Success;
            }

            var results = await manager.UpdateAsync(wanted.Count == 0 ? null : wanted, context.Log(), context.CancellationToken).ConfigureAwait(false);
            if (results.Count == 0)
            {
                if (context.Json)
                {
                    context.WriteJson(Array.Empty<object>());
                }

                context.Info("[green]Everything is up to date.[/]");
                return ExitCodes.Success;
            }

            return WriteInstallResults(context, results);
        });
        return update;
    }

    private static Command EnableCommand(CliContext context, bool enable)
    {
        var mods = new Argument<string[]>("mod") { Description = "Mods to change: ids, Workshop URLs or titles.", Arity = ArgumentArity.ZeroOrMore };
        var all = new Option<bool>("--all") { Description = enable ? "Enable every mod in the library." : "Disable every managed mod." };

        var command = new Command(
            enable ? "enable" : "disable",
            enable
                ? "Switch managed mods on: link (or copy) them into the game's workshop_wip folder."
                : "Switch managed mods off. Their files stay in the library.");
        command.Arguments.Add(mods);
        command.Options.Add(all);
        command.Run(parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            var references = parse.GetValue(mods) ?? [];
            if (references.Length == 0 && !parse.GetValue(all))
            {
                throw new UsageException("Name at least one mod, or pass --all.");
            }

            var ids = parse.GetValue(all)
                ? manager.Library.Ids().ToList()
                : references.Select(r => context.ResolveInstalled(r).Id).Distinct().ToList();
            return WriteOutcomes(context, manager.SetEnabled(ids, enable, context.DryRun));
        });
        return command;
    }

    private static Command RemoveCommand(CliContext context)
    {
        var mods = new Argument<string[]>("mod") { Description = "Mods to remove: ids, Workshop URLs or titles.", Arity = ArgumentArity.OneOrMore };
        var remove = new Command("remove", "Delete managed mods from the library, or uninstall loose-file packs.");
        remove.Aliases.Add("rm");
        remove.Aliases.Add("uninstall");
        remove.Arguments.Add(mods);
        remove.Run(parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            var targets = parse.GetValue(mods)!.Select(context.ResolveInstalled).DistinctBy(m => m.Id).ToList();
            var needed = manager.State.Saves.Where(s => s.RequiredMods.Intersect(targets.Select(t => t.Id)).Any()).Select(s => s.Name).ToList();

            if (needed.Count > 0)
            {
                context.Info($"[yellow]Used by {needed.Count} save(s): {Markup.Escape(string.Join(", ", needed.Take(5)))}{(needed.Count > 5 ? ", …" : "")}. Those saves will lose the objects.[/]");
            }

            if (!context.Confirm($"Remove {targets.Count} mod(s): {string.Join(", ", targets.Select(t => t.Title))}?"))
            {
                context.Info("Nothing was removed.");
                return ExitCodes.Success;
            }

            var done = new List<object>();
            var failed = 0;
            foreach (var target in targets)
            {
                try
                {
                    if (!context.DryRun)
                    {
                        manager.Remove(target.Id);
                    }

                    done.Add(new { id = target.Id, title = target.Title, removed = true, message = context.DryRun ? "Would be removed." : "Removed." });
                    context.Info($"{(context.DryRun ? "Would remove" : "Removed")} [bold]{Markup.Escape(target.Title)}[/].");
                }
                catch (ModManagerException ex)
                {
                    failed++;
                    done.Add(new { id = target.Id, title = target.Title, removed = false, message = ex.Message });
                    context.Info($"[red]{Markup.Escape(target.Title)}: {Markup.Escape(ex.Message)}[/]");
                }
            }

            if (context.Json)
            {
                context.WriteJson(done);
            }

            return BatchExitCode(targets.Count - failed, failed);
        });
        return remove;
    }

    private static Command AdoptCommand(CliContext context)
    {
        var folders = new Argument<string[]>("folder") { Description = "Names of folders inside workshop_wip.", Arity = ArgumentArity.ZeroOrMore };
        var all = new Option<bool>("--all") { Description = "Adopt every folder in workshop_wip that the manager does not own." };

        var adopt = new Command(
            "adopt",
            "Take over mods that were copied into workshop_wip by hand, so they can be managed.");
        adopt.Arguments.Add(folders);
        adopt.Options.Add(all);
        adopt.Run(parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            var unmanaged = manager.State.Mods.Where(m => m.Origin == ModOrigin.LocalWip).ToList();
            var names = parse.GetValue(all)
                ? unmanaged.Select(m => Path.GetFileName(m.Path)).ToList()
                : (parse.GetValue(folders) ?? []).ToList();

            if (names.Count == 0)
            {
                if (parse.GetValue(all))
                {
                    context.Info("There is nothing to adopt: every folder in workshop_wip is already managed.");
                    if (context.Json)
                    {
                        context.WriteJson(Array.Empty<object>());
                    }

                    return ExitCodes.Success;
                }

                throw new UsageException("Name at least one folder, or pass --all.");
            }

            var report = new List<object>();
            var failed = 0;
            foreach (var name in names)
            {
                try
                {
                    var id = context.DryRun ? 0UL : manager.Adopt(name);
                    report.Add(new { folder = name, id, adopted = true, message = context.DryRun ? "Would be adopted." : "Adopted." });
                    context.Info(context.DryRun ? $"Would adopt [bold]{Markup.Escape(name)}[/]." : $"Adopted [bold]{Markup.Escape(manager.TitleOf(id))}[/] ({id}).");
                }
                catch (Exception ex) when (ex is ModManagerException or InvalidDataException)
                {
                    failed++;
                    report.Add(new { folder = name, id = 0UL, adopted = false, message = ex.Message });
                    context.Info($"[red]{Markup.Escape(name)}: {Markup.Escape(ex.Message)}[/]");
                }
            }

            if (context.Json)
            {
                context.WriteJson(report);
            }

            return BatchExitCode(names.Count - failed, failed);
        });
        return adopt;
    }

    private static Command ConvertCommand(CliContext context)
    {
        var mods = new Argument<string[]>("mod") { Description = "Steam subscriptions to copy: ids, URLs or titles.", Arity = ArgumentArity.OneOrMore };
        var convert = new Command(
            "convert",
            "Copy Steam subscriptions into the library, to manage them after unsubscribing in Steam.");
        convert.Arguments.Add(mods);
        convert.Run(parse =>
        {
            context.RequireGame();
            var manager = context.Manager;
            var report = new List<object>();
            foreach (var target in parse.GetValue(mods)!.Select(context.ResolveInstalled).DistinctBy(m => m.Id).ToList())
            {
                if (!context.DryRun)
                {
                    manager.ConvertSubscription(target.Id);
                }

                report.Add(new { id = target.Id, title = target.Title });
                context.Info($"{(context.DryRun ? "Would copy" : "Copied")} [bold]{Markup.Escape(target.Title)}[/] into the library.");
            }

            context.Info("[grey]Unsubscribe from these items in Steam, then run 'wrmm enable <id>'. While subscribed, Steam keeps loading its own copy.[/]");
            if (context.Json)
            {
                context.WriteJson(report);
            }

            return ExitCodes.Success;
        });
        return convert;
    }

    private static int WriteInstallResults(CliContext context, IReadOnlyList<InstallResult> results)
    {
        var failed = results.Count(r => r.Status is InstallStatus.Failed or InstallStatus.NotFound);

        if (context.Json)
        {
            context.WriteJson(results.Select(r => new { id = r.Id, title = r.Title, status = r.Status, message = r.Message, requested = r.Requested }));
        }
        else
        {
            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn("ID");
            table.AddColumn("Title");
            table.AddColumn("Result");
            table.AddColumn("Details");
            foreach (var r in results)
            {
                table.AddRow(
                    r.Id == 0 ? "–" : r.Id.ToString(),
                    Markup.Escape(r.Title) + (r.Requested ? "" : " [grey](required)[/]"),
                    Render.InstallStatusMarkup(r.Status),
                    Markup.Escape(r.Message));
            }

            context.Console.Write(table);
        }

        return BatchExitCode(results.Count - failed, failed);
    }

    private static int WriteOutcomes(CliContext context, IReadOnlyList<DeployOutcome> outcomes)
    {
        var manager = context.Manager;
        ulong IdOf(DeployOp op) => op switch
        {
            DeployOp.Deploy d => d.ModId,
            DeployOp.Undeploy u => u.ModId,
            DeployOp.Redeploy r => r.ModId,
            DeployOp.Blocked b => b.ModId,
            _ => 0,
        };

        if (context.Json)
        {
            context.WriteJson(outcomes.Select(o => new { id = IdOf(o.Operation), title = manager.TitleOf(IdOf(o.Operation)), success = o.Success, message = o.Message }));
        }
        else if (outcomes.Count == 0)
        {
            context.Info("[grey]Nothing to change.[/]");
        }
        else
        {
            foreach (var o in outcomes)
            {
                var id = IdOf(o.Operation);
                context.Info($"{(o.Success ? "[green]✓[/]" : "[red]✗[/]")} {Markup.Escape(manager.TitleOf(id))} [grey]({id})[/]: {Markup.Escape(o.Message)}");
            }
        }

        var failed = outcomes.Count(o => !o.Success);
        return BatchExitCode(outcomes.Count - failed, failed);
    }
}
