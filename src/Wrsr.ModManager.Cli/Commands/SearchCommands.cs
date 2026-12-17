using System.CommandLine;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Workshop;

namespace Wrsr.ModManager.Cli;

/// <summary>Where <c>wrmm search</c> looks.</summary>
public enum SearchScope
{
    /// <summary>The Steam Workshop.</summary>
    Workshop,

    /// <summary>The installed mods.</summary>
    Library,

    /// <summary>Installed mods and every Workshop item seen so far, ranked together.</summary>
    All,
}

public static partial class CliApp
{
    private const string QueryHelp =
        "Words, \"exact phrases\", -excluded words and filters such as type:vehicle tag:bus author:name "
        + "is:enabled is:outdated origin:steam size:>50mb updated:>2026-01 sort:updated. See docs/user-guide/search.md.";

    private static Command ListCommand(CliContext context)
    {
        var query = new Argument<string[]>("query") { Description = "Optional filter. " + QueryHelp, Arity = ArgumentArity.ZeroOrMore };
        var limit = new Option<int>("--limit", "-n") { Description = "Show at most this many mods (0 = all).", DefaultValueFactory = _ => 0 };
        var facets = new Option<bool>("--facets") { Description = "Also show how many mods there are per type, tag, source and state." };

        var list = new Command("list", "List the installed mods, optionally filtered with the search syntax.");
        list.Aliases.Add("ls");
        list.Arguments.Add(query);
        list.Options.Add(limit);
        list.Options.Add(facets);
        list.Run(parse =>
        {
            context.RequireGame();
            var raw = string.Join(' ', parse.GetValue(query) ?? []);
            var parsed = Query.Parse(raw, DateTimeOffset.UtcNow);

            // A plain listing reads best alphabetically; a text search keeps its ranking.
            if (!parsed.HasExplicitSort && parsed.Terms.Length == 0)
            {
                raw = Query.SetSort(raw, SortKey.Name);
            }

            var max = parse.GetValue(limit);
            var results = context.Manager.SearchLibrary(raw, 0, max <= 0 ? int.MaxValue : max);
            WriteResults(context, results, parse.GetValue(facets), showOrigin: true, footer: null, extraJson: null);
            return ExitCodes.Success;
        });
        return list;
    }

    private static Command SearchCommand(CliContext context)
    {
        var query = new Argument<string[]>("query") { Description = QueryHelp, Arity = ArgumentArity.ZeroOrMore };
        var scope = new Option<SearchScope>("--scope", "-s")
        {
            Description = "Where to search: workshop (Steam Workshop), library (installed mods) or all (both, ranked together).",
            DefaultValueFactory = _ => SearchScope.Workshop,
        };
        var page = new Option<int>("--page", "-p") { Description = "Page of results, starting at 1.", DefaultValueFactory = _ => 1 };
        var limit = new Option<int>("--limit", "-n") { Description = "Results per page for the library and all scopes (the Workshop always returns 30).", DefaultValueFactory = _ => 30 };
        var facets = new Option<bool>("--facets") { Description = "Also show result counts per type, tag, source and state." };

        var search = new Command("search", "Search the Steam Workshop (default), the installed mods, or both.");
        search.Arguments.Add(query);
        search.Options.Add(scope);
        search.Options.Add(page);
        search.Options.Add(limit);
        search.Options.Add(facets);
        search.Run(async parse =>
        {
            // Searching the Workshop works without a game; installed state is shown when one is selected.
            if (context.GameOverride is not null || context.Manager.Game is not null || parse.GetValue(scope) == SearchScope.Library)
            {
                context.RequireGame();
            }

            var raw = string.Join(' ', parse.GetValue(query) ?? []);
            var pageNumber = Math.Max(1, parse.GetValue(page));
            var size = Math.Clamp(parse.GetValue(limit), 1, 200);
            context.Manager.RememberSearch(raw);

            switch (parse.GetValue(scope))
            {
                case SearchScope.Library:
                {
                    var results = context.Manager.SearchLibrary(raw, (pageNumber - 1) * size, size);
                    WriteResults(context, results, parse.GetValue(facets), showOrigin: true, PageFooter(results, pageNumber, size), null);
                    return ExitCodes.Success;
                }

                case SearchScope.All:
                {
                    var found = await context.Manager.SearchEverythingAsync(raw, (pageNumber - 1) * size, size, context.CancellationToken).ConfigureAwait(false);
                    WriteNotice(context, found);
                    WriteResults(context, found.Results, parse.GetValue(facets), showOrigin: true, PageFooter(found.Results, pageNumber, size), new { offline = found.Offline, notice = found.Notice });
                    return ExitCodes.Success;
                }

                default:
                {
                    var found = await context.Manager.SearchWorkshopAsync(raw, pageNumber, context.CancellationToken).ConfigureAwait(false);
                    WriteNotice(context, found);
                    var footer = found.PageCount > 1
                        ? $"Page {found.Page} of {found.PageCount} ({found.TotalOnSteam:N0} items on the Workshop). Next: --page {Math.Min(found.PageCount, found.Page + 1)}"
                        : null;
                    WriteResults(
                        context, found.Results, parse.GetValue(facets), showOrigin: false, footer,
                        new { page = found.Page, pageCount = found.PageCount, totalOnSteam = found.TotalOnSteam, offline = found.Offline, notice = found.Notice });
                    return ExitCodes.Success;
                }
            }
        });
        return search;
    }

    private static Command InfoCommand(CliContext context)
    {
        var mod = new Argument<string>("mod") { Description = "An id, a Workshop URL, or (for installed mods) a title or part of one." };
        var info = new Command("info", "Show everything known about one mod: files, objects, requirements and problems.");
        info.Arguments.Add(mod);
        info.Run(async parse =>
        {
            var reference = parse.GetValue(mod)!;
            if (context.GameOverride is not null || context.Manager.Game is not null)
            {
                context.RequireGame();
            }

            var manager = context.Manager;
            InstalledMod? installed = null;
            WorkshopItem? item = null;

            if (WorkshopCatalog.TryParseItemReference(reference, out var id))
            {
                installed = manager.State.Mods.FirstOrDefault(m => m.Id == id);
            }
            else
            {
                installed = context.ResolveInstalled(reference);
                id = installed.Id;
            }

            if (!ModManagerService.IsLocalId(id) && installed?.Origin != ModOrigin.LoosePack)
            {
                try
                {
                    item = await manager.Catalog.GetWithRequirementsAsync(id, context.CancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is WorkshopException or HttpRequestException)
                {
                    item = manager.Catalog.TryGetCached(id);
                    context.Info($"[yellow]Steam could not be reached; showing what is known locally.[/] [grey]({Markup.Escape(ex.Message)})[/]");
                }
            }

            if (installed is null && item is null)
            {
                throw new ModManagerException($"Nothing is known about {id}: it is not installed and not a visible Workshop item.");
            }

            WriteInfo(context, id, installed, item);
            return ExitCodes.Success;
        });
        return info;
    }

    private static void WriteNotice(CliContext context, WorkshopSearchResults found)
    {
        if (found.Notice.Length > 0)
        {
            context.Info((found.Offline ? "[yellow]" : "[grey]") + Markup.Escape(found.Notice) + "[/]");
        }
    }

    private static string? PageFooter(SearchResults results, int page, int size) =>
        results.Total > results.Offset + results.Hits.Length || page > 1
            ? $"Showing {results.Offset + 1}–{results.Offset + results.Hits.Length} of {results.Total}. Next: --page {page + 1}"
            : null;

    private static void WriteResults(CliContext context, SearchResults results, bool facets, bool showOrigin, string? footer, object? extraJson)
    {
        if (context.Json)
        {
            context.WriteJson(new
            {
                query = results.Query.Raw,
                total = results.Total,
                offset = results.Offset,
                correctedQuery = results.CorrectedQuery,
                warnings = results.Query.Warnings,
                results = results.Hits.Select(h => Render.ModJson(h.Doc)),
                facets = results.Facets.ToDictionary(f => f.Field, f => f.Values.Select(v => new { value = v.Value, label = v.Label, count = v.Count, selected = v.Selected })),
                paging = extraJson,
            });
            return;
        }

        foreach (var warning in results.Query.Warnings)
        {
            context.Info("[yellow]" + Markup.Escape(warning) + "[/]");
        }

        if (results.CorrectedQuery.Length > 0)
        {
            context.Info($"Showing results for [bold]{Markup.Escape(results.CorrectedQuery)}[/].");
        }

        if (results.Hits.Length == 0)
        {
            context.Info(Query.IsEmpty(results.Query)
                ? "Nothing here yet. Try 'wrmm search' to browse the Workshop or 'wrmm install <id>' to add a mod."
                : "No mods match. Check the spelling, drop a filter, or search another scope with --scope.");
        }
        else
        {
            context.Console.Write(Render.ModTable(results.Hits, results.HighlightTerms, showOrigin, showSnippet: true));
            context.Info($"[grey]{results.Total:N0} mod(s){(results.Hits.Length < results.Total ? $", {results.Hits.Length} shown" : "")}.[/]");
        }

        if (facets)
        {
            foreach (var line in Render.FacetLines(results))
            {
                context.Info(line);
            }
        }

        if (footer is not null)
        {
            context.Info("[grey]" + Markup.Escape(footer) + "[/]");
        }
    }

    private static void WriteInfo(CliContext context, ulong id, InstalledMod? installed, WorkshopItem? item)
    {
        var manager = context.Manager;
        var state = manager.State;
        var title = item?.Title is { Length: > 0 } t ? t : installed?.Title ?? id.ToString();
        var description = BBCode.ToPlainText(installed?.Description is { Length: > 0 } d ? d : item?.Description ?? "");
        var requires = item?.RequiredItems ?? [];
        var category = installed is not null && installed.Category != ModCategory.Unknown ? installed.Category : item?.Category ?? ModCategory.Unknown;
        var requiredBy = state.Mods
            .Where(m => manager.Catalog.TryGetCached(m.Id)?.RequiredItems.Contains(id) == true)
            .Select(m => m.Id)
            .ToList();
        var saves = state.Saves.Where(s => s.RequiredMods.Contains(id)).Select(s => s.Name).ToList();
        var outdated = item is not null && state.InstalledVersions.TryGetValue(id, out var have) && item.UpdatedUtc > have.AddSeconds(1);

        if (context.Json)
        {
            context.WriteJson(new
            {
                id,
                title,
                category = ModCategoryModule.Slug(category),
                installed = installed is not null,
                enabled = installed?.Enabled ?? false,
                origin = installed is null ? "workshop" : SearchDocModule.OriginSlug(installed.Origin),
                outdated,
                author = item?.AuthorName ?? "",
                authorId = item?.AuthorId ?? 0,
                path = installed?.Path ?? "",
                sizeBytes = installed?.SizeBytes ?? item?.FileSizeBytes ?? 0,
                fileCount = installed?.FileCount ?? 0,
                updatedUtc = item?.UpdatedUtc ?? installed?.UpdatedUtc,
                subscriptions = item?.Subscriptions ?? 0,
                tags = (item?.Tags ?? []).Concat(installed?.Tags ?? []).Distinct(),
                objects = (installed?.Objects ?? []).Select(o => new { name = o.Name, kind = ModCategoryModule.Slug(o.Kind), present = o.Present }),
                hasPluginDll = installed?.HasPluginDll ?? false,
                requires = requires.Select(r => new { id = r, title = manager.TitleOf(r), installed = state.Mods.Any(m => m.Id == r), enabled = state.Mods.Any(m => m.Id == r && m.Enabled) }),
                requiredDlc = item?.RequiredDlc ?? [],
                requiredBy,
                usedBySaves = saves,
                problems = (installed?.Problems ?? []).Select(p => new { code = p.Code, severity = p.Severity, message = p.Message }),
                workshopUrl = ModManagerService.IsLocalId(id) ? "" : GameLauncher.WorkshopPageUrl(id),
                description,
            });
            return;
        }

        context.Console.Write(new Rule($"[bold]{Markup.Escape(title)}[/]").LeftJustified().RuleStyle("grey"));
        var grid = new Grid().AddColumn(new GridColumn().NoWrap().PadRight(3)).AddColumn();
        grid.AddRow("[grey]Id[/]", Render.IdText(id));
        grid.AddRow("[grey]Type[/]", Markup.Escape(ModCategoryModule.DisplayName(category)));
        grid.AddRow(
            "[grey]State[/]",
            installed is null
                ? "[grey]not installed[/] – 'wrmm install " + id + "' adds it"
                : (installed.Enabled ? "[green]enabled[/]" : "[grey]disabled[/]") + (outdated ? ", [yellow]update available[/]" : "")
                  + $" [grey]({Markup.Escape(SearchDocModule.OriginDisplayName(installed.Origin))})[/]");

        if (item is not null)
        {
            if (item.AuthorName.Length > 0)
            {
                grid.AddRow("[grey]Author[/]", Markup.Escape(item.AuthorName));
            }

            grid.AddRow("[grey]Workshop[/]", $"{item.Subscriptions:N0} subscribers, updated {Render.Date(item.UpdatedUtc)}");
            grid.AddRow("[grey]Page[/]", GameLauncher.WorkshopPageUrl(id));
        }

        if (installed is not null)
        {
            grid.AddRow("[grey]Files[/]", $"{installed.FileCount} files, {Text.FormatSize(installed.SizeBytes)}");
            grid.AddRow("[grey]Folder[/]", Markup.Escape(installed.Path));
        }
        else if (item is not null)
        {
            grid.AddRow("[grey]Download[/]", Text.FormatSize(item.FileSizeBytes));
        }

        var tags = (item?.Tags ?? []).Concat(installed?.Tags ?? []).Distinct().ToList();
        if (tags.Count > 0)
        {
            grid.AddRow("[grey]Tags[/]", Markup.Escape(string.Join(", ", tags)));
        }

        if (installed is { Objects.Length: > 0 })
        {
            grid.AddRow("[grey]Adds[/]", string.Join(", ", installed.Objects.Select(o => Markup.Escape(o.Name) + (o.Present ? "" : " [red](missing)[/]"))));
        }

        if (installed is { HasPluginDll: true })
        {
            grid.AddRow("[grey]Plugin[/]", "[yellow]Contains DLL code that runs inside the game. Install only from authors you trust.[/]");
        }

        if (requires.Length > 0)
        {
            grid.AddRow("[grey]Requires[/]", string.Join("\n", requires.Select(r =>
            {
                var have = state.Mods.FirstOrDefault(m => m.Id == r);
                var mark = have is null ? "[red]not installed[/]" : have.Enabled ? "[green]enabled[/]" : "[yellow]disabled[/]";
                return $"{r}  {Markup.Escape(manager.TitleOf(r))}  {mark}";
            })));
        }

        if (item is { RequiredDlc.Length: > 0 })
        {
            grid.AddRow("[grey]Needs DLC[/]", Markup.Escape(string.Join(", ", item.RequiredDlc)));
        }

        if (requiredBy.Count > 0)
        {
            grid.AddRow("[grey]Required by[/]", Markup.Escape(string.Join(", ", requiredBy.Select(manager.TitleOf))));
        }

        if (saves.Count > 0)
        {
            grid.AddRow("[grey]Used by saves[/]", Markup.Escape(string.Join(", ", saves)));
        }

        foreach (var problem in installed?.Problems ?? [])
        {
            grid.AddRow(Render.SeverityMarkup(problem.Severity), Markup.Escape(problem.Message));
        }

        context.Console.Write(grid);
        if (description.Length > 0)
        {
            context.Console.WriteLine();
            context.Console.WriteLine(description.Length > 1500 ? description[..1500] + "…" : description);
        }
    }
}
