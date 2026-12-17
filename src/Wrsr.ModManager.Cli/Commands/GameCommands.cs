using System.CommandLine;
using Spectre.Console;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.Cli;

public static partial class CliApp
{
    private static Command GameCommand(CliContext context)
    {
        var game = new Command("game", "Find, choose and start the copy of the game to manage.");

        var detect = new Command("detect", "Find the game on Steam, GOG and Epic. Selects the first copy when none is selected yet.");
        detect.Run(_ =>
        {
            var manager = context.Manager;
            var found = manager.DetectGames();
            if (manager.Game is null && found.Count > 0 && !context.DryRun)
            {
                manager.UseGame(found[0].RootPath, found[0].Platform);
            }

            var selected = manager.Game;
            var all = selected is not null && found.All(g => g.RootPath != selected.RootPath) ? found.Append(selected).ToList() : found.ToList();

            if (context.Json)
            {
                context.WriteJson(all.Select(g => Render.GameJson(g, g.RootPath == selected?.RootPath)));
                return all.Count > 0 ? ExitCodes.Success : ExitCodes.NoGame;
            }

            if (all.Count == 0)
            {
                throw new NoGameException();
            }

            var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey);
            table.AddColumn("");
            table.AddColumn("Store");
            table.AddColumn("Folder");
            table.AddColumn("Build");
            foreach (var g in all)
            {
                table.AddRow(g.RootPath == selected?.RootPath ? "[green]●[/]" : "", Render.Platform(g.Platform), Markup.Escape(g.RootPath), Markup.Escape(g.BuildId.Length > 0 ? g.BuildId : "–"));
            }

            context.Console.Write(table);
            context.Info("[grey]● marks the copy that is managed. Change it with 'wrmm game use <folder>'.[/]");
            return ExitCodes.Success;
        });

        var path = new Argument<string>("folder") { Description = "The game folder (the one that contains SOVIET64.exe), or any folder inside it." };
        var platform = new Option<StorePlatform?>("--platform")
        {
            Description = "Which store the copy came from: steam, gog, epic or standalone. Detected when omitted.",
        };
        var use = new Command("use", "Choose the copy of the game to manage and remember it.");
        use.Arguments.Add(path);
        use.Options.Add(platform);
        use.Run(parse =>
        {
            var selected = context.Manager.UseGame(parse.GetValue(path)!, parse.GetValue(platform), remember: !context.DryRun);
            if (context.Json)
            {
                context.WriteJson(Render.GameJson(selected, true));
            }
            else
            {
                context.Info($"Managing the {Render.Platform(selected.Platform)} copy in [bold]{Markup.Escape(selected.RootPath)}[/].");
            }

            return ExitCodes.Success;
        });

        var show = new Command("show", "Show the managed copy, where its mods live and how many are installed.");
        show.Run(_ =>
        {
            var selected = context.RequireGame();
            var state = context.Manager.State;
            var counts = state.Mods.GroupBy(m => m.Origin).ToDictionary(g => g.Key, g => g.Count());
            int Count(ModOrigin origin) => counts.GetValueOrDefault(origin);

            if (context.Json)
            {
                context.WriteJson(new
                {
                    game = Render.GameJson(selected, true),
                    libraryPath = context.Manager.Library.RootPath,
                    dataPath = context.Manager.Paths.Root,
                    mods = new
                    {
                        steamSubscribed = Count(ModOrigin.SteamSubscribed),
                        managed = Count(ModOrigin.Managed),
                        unmanaged = Count(ModOrigin.LocalWip),
                        loosePacks = Count(ModOrigin.LoosePack),
                        enabled = state.Mods.Count(m => m.Enabled),
                    },
                    saves = state.Saves.Count,
                    issues = state.Issues.Count,
                });
                return ExitCodes.Success;
            }

            var grid = new Grid().AddColumn(new GridColumn().NoWrap().PadRight(3)).AddColumn();
            grid.AddRow("[grey]Store[/]", Render.Platform(selected.Platform));
            grid.AddRow("[grey]Game folder[/]", Markup.Escape(selected.RootPath));
            grid.AddRow("[grey]Manual mods[/]", Markup.Escape(selected.WorkshopWipPath));
            if (selected.SteamWorkshopPath.Length > 0)
            {
                grid.AddRow("[grey]Steam Workshop[/]", Markup.Escape(selected.SteamWorkshopPath));
            }

            grid.AddRow("[grey]Saves[/]", Markup.Escape(selected.SavePath) + $" ({state.Saves.Count})");
            grid.AddRow("[grey]Mod library[/]", Markup.Escape(context.Manager.Library.RootPath));
            grid.AddRow(
                "[grey]Mods[/]",
                $"{state.Mods.Count} installed, {state.Mods.Count(m => m.Enabled)} enabled "
                + $"[grey]({Count(ModOrigin.Managed)} managed, {Count(ModOrigin.SteamSubscribed)} Steam subscriptions, {Count(ModOrigin.LocalWip)} unmanaged, {Count(ModOrigin.LoosePack)} loose packs)[/]");
            grid.AddRow("[grey]Health[/]", state.Issues.Count == 0 ? "[green]no issues[/]" : $"[yellow]{state.Issues.Count} issue(s)[/] – run 'wrmm doctor'");
            context.Console.Write(grid);
            return ExitCodes.Success;
        });

        var launch = new Command("launch", "Start the game.");
        launch.Run(_ =>
        {
            var selected = context.RequireGame();
            if (context.DryRun)
            {
                context.Info($"Would start {Markup.Escape(selected.ExecutablePath)}.");
                return ExitCodes.Success;
            }

            if (!GameLauncher.TryLaunch(selected, out var error))
            {
                throw new ModManagerException(error);
            }

            context.Info("The game is starting.");
            return ExitCodes.Success;
        });

        game.Subcommands.Add(detect);
        game.Subcommands.Add(use);
        game.Subcommands.Add(show);
        game.Subcommands.Add(launch);
        return game;
    }
}
