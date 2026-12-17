using System.Text;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.Cli;

/// <summary>Turns domain objects into console tables and JSON-friendly shapes.</summary>
internal static class Render
{
    public static string Platform(StorePlatform platform) => platform switch
    {
        StorePlatform.Steam => "Steam",
        StorePlatform.Gog => "GOG",
        StorePlatform.Epic => "Epic Games",
        _ => "standalone",
    };

    public static string Date(DateTimeOffset value) =>
        value.Year < 1980 ? "–" : value.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The state of a mod in one or two words, coloured.</summary>
    public static string StateMarkup(SearchDoc doc)
    {
        var parts = new List<string>();
        if (!doc.Installed)
        {
            parts.Add("[grey]not installed[/]");
        }
        else if (doc.Enabled)
        {
            parts.Add("[green]enabled[/]");
        }
        else
        {
            parts.Add("[grey]disabled[/]");
        }

        if (doc.Outdated)
        {
            parts.Add("[yellow]update[/]");
        }

        if (doc.MissingDependencies)
        {
            parts.Add("[red]needs mods[/]");
        }

        if (doc.HasProblems)
        {
            parts.Add("[red]problem[/]");
        }

        return string.Join(", ", parts);
    }

    public static string StateText(SearchDoc doc) => Markup.Remove(StateMarkup(doc));

    /// <summary>Escapes text for the console and marks the parts that matched the query.</summary>
    public static string Highlighted(string text, string[] terms)
    {
        var spans = Highlight.Spans(terms, text);
        if (spans.Length == 0)
        {
            return Markup.Escape(text);
        }

        var builder = new StringBuilder();
        var position = 0;
        foreach (var span in spans)
        {
            builder.Append(Markup.Escape(text[position..span.Start]));
            builder.Append("[bold yellow]").Append(Markup.Escape(text.Substring(span.Start, span.Length))).Append("[/]");
            position = span.Start + span.Length;
        }

        return builder.Append(Markup.Escape(text[position..])).ToString();
    }

    /// <summary>A table of mods: one row per search hit.</summary>
    public static Table ModTable(IEnumerable<SearchHit> hits, string[] highlightTerms, bool showOrigin, bool showSnippet)
    {
        var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
        table.AddColumn("ID");
        table.AddColumn("Title");
        table.AddColumn("Type");
        if (showOrigin)
        {
            table.AddColumn("Source");
        }

        table.AddColumn("State");
        table.AddColumn(new TableColumn("Size").RightAligned());
        table.AddColumn("Updated");

        foreach (var hit in hits)
        {
            var doc = hit.Doc;
            var title = Highlighted(doc.Title.Length > 0 ? doc.Title : "(untitled)", highlightTerms);
            if (doc.Author.Length > 0)
            {
                title += " [grey]by " + Highlighted(doc.Author, highlightTerms) + "[/]";
            }

            if (showSnippet && highlightTerms.Length > 0 && doc.Description.Length > 0)
            {
                var snippet = Highlight.Snippet(highlightTerms, doc.Description, 90);
                if (snippet.Spans.Length > 0)
                {
                    title += "\n[grey]" + Highlighted(snippet.Text, highlightTerms) + "[/]";
                }
            }

            var cells = new List<string> { IdText(doc.Id), title, Markup.Escape(ModCategoryModule.DisplayName(doc.Category)) };
            if (showOrigin)
            {
                cells.Add(doc.Installed ? Markup.Escape(SearchDocModule.OriginDisplayName(doc.Origin)) : "Workshop");
            }

            cells.Add(StateMarkup(doc));
            cells.Add(Text.FormatSize(doc.SizeBytes));
            cells.Add(Date(doc.UpdatedUtc));
            table.AddRow(cells.ToArray());
        }

        return table;
    }

    /// <summary>Loose packs have synthetic ids that mean nothing to people; show a dash instead.</summary>
    public static string IdText(ulong id) => id >= 0xFFFF_0000_0000_0000UL ? "pack" : id.ToString();

    public static object ModJson(SearchDoc doc) => new
    {
        id = doc.Id,
        title = doc.Title,
        author = doc.Author,
        category = ModCategoryModule.Slug(doc.Category),
        origin = doc.Installed ? SearchDocModule.OriginSlug(doc.Origin) : "workshop",
        installed = doc.Installed,
        enabled = doc.Enabled,
        outdated = doc.Outdated,
        missingDependencies = doc.MissingDependencies,
        hasPlugin = doc.HasPlugin,
        hasProblems = doc.HasProblems,
        sizeBytes = doc.SizeBytes,
        updatedUtc = doc.UpdatedUtc,
        subscriptions = doc.Subscriptions,
        tags = doc.Tags,
        requiredDlc = doc.RequiredDlc,
    };

    public static object GameJson(GameInstall game, bool selected) => new
    {
        platform = game.Platform,
        path = game.RootPath,
        workshopWipPath = game.WorkshopWipPath,
        savePath = game.SavePath,
        steamWorkshopPath = game.SteamWorkshopPath,
        executable = game.ExecutablePath,
        buildId = game.BuildId,
        selected,
    };

    public static string SeverityMarkup(Severity severity) => severity switch
    {
        Severity.Error => "[red]error[/]",
        Severity.Warning => "[yellow]warning[/]",
        _ => "[blue]info[/]",
    };

    public static string InstallStatusMarkup(InstallStatus status) => status switch
    {
        InstallStatus.Installed => "[green]installed[/]",
        InstallStatus.Updated => "[green]updated[/]",
        InstallStatus.UpToDate => "[grey]up to date[/]",
        InstallStatus.ManagedBySteam => "[blue]left to Steam[/]",
        InstallStatus.NotFound => "[red]not found[/]",
        _ => "[red]failed[/]",
    };

    /// <summary>Facet counts as compact lines: <c>Type: Building (12) · Vehicle (4)</c>.</summary>
    public static IEnumerable<string> FacetLines(SearchResults results)
    {
        foreach (var facet in results.Facets.Where(f => f.Values.Length > 0))
        {
            var values = facet.Values.Take(8).Select(v =>
                (v.Selected ? "[bold]" : "") + Markup.Escape($"{v.Label} ({v.Count})") + (v.Selected ? "[/]" : ""));
            yield return $"[grey]{Markup.Escape(facet.Title)}[/] [grey]({Markup.Escape(facet.Field)}:)[/] " + string.Join(" · ", values);
        }
    }
}
