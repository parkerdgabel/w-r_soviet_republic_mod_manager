using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Discovery;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Services.Tests;

public sealed class DiscoveryTests : IDisposable
{
    private readonly GameFixture _machine = new();

    public void Dispose() => _machine.Dispose();

    [Fact]
    public void Finds_nothing_on_a_machine_without_the_game()
    {
        Assert.Empty(_machine.Locator.FindAll());
        Assert.Null(_machine.Locator.FindSteamInstallation());
    }

    [Fact]
    public void Finds_the_steam_copy_through_the_library_listing()
    {
        var folder = _machine.AddSteamGame();

        var game = Assert.Single(_machine.Locator.FindAll());

        Assert.Equal(StorePlatform.Steam, game.Platform);
        Assert.Equal(folder, game.RootPath);
        Assert.Equal(Path.Combine(folder, "media_soviet", "workshop_wip"), game.WorkshopWipPath);
        Assert.Equal(_machine.SteamWorkshopContent, game.SteamWorkshopPath);
        Assert.Equal("15000000", game.BuildId);
        Assert.Equal(Path.Combine(folder, "SOVIET64.exe"), game.ExecutablePath);
    }

    [Fact]
    public void Reads_the_most_recent_steam_user()
    {
        _machine.AddSteamGame();

        Assert.Equal(GameFixture.LocalSteamUser, _machine.Locator.FindSteamInstallation()!.LocalUserId);
    }

    [Fact]
    public void Finds_the_gog_copy_through_the_registry()
    {
        var folder = _machine.AddStandaloneGame("GOG Soviet Republic");
        _machine.RegisterGog(folder);

        var game = Assert.Single(_machine.Locator.FindAll());

        Assert.Equal(StorePlatform.Gog, game.Platform);
        Assert.Equal(folder, game.RootPath);
        Assert.Equal("", game.SteamWorkshopPath);
    }

    [Fact]
    public void Finds_the_epic_copy_through_the_launcher_manifest()
    {
        var folder = _machine.AddStandaloneGame("EpicSoviet");
        _machine.RegisterEpic(folder);

        var game = Assert.Single(_machine.Locator.FindAll());

        Assert.Equal(StorePlatform.Epic, game.Platform);
        Assert.Equal(folder, game.RootPath);
    }

    [Fact]
    public void Lists_every_copy_when_several_stores_have_the_game()
    {
        _machine.AddSteamGame();
        _machine.RegisterGog(_machine.AddStandaloneGame("gog"));
        _machine.RegisterEpic(_machine.AddStandaloneGame("epic"));

        var platforms = _machine.Locator.FindAll().Select(g => g.Platform).ToList();

        Assert.Equal([StorePlatform.Steam, StorePlatform.Gog, StorePlatform.Epic], platforms);
    }

    [Fact]
    public void A_stale_registry_entry_is_ignored()
    {
        _machine.RegisterGog(Path.Combine(_machine.Root, "games", "uninstalled"));

        Assert.Empty(_machine.Locator.FindAll());
    }

    [Fact]
    public void Accepts_a_plain_folder_as_a_standalone_copy()
    {
        var folder = _machine.AddStandaloneGame();

        var game = _machine.Locator.FromPath(folder);

        Assert.NotNull(game);
        Assert.Equal(StorePlatform.Standalone, game.Platform);
        Assert.Equal(Path.Combine(folder, "media_soviet", "save"), game.SavePath);
    }

    [Theory]
    [InlineData("media_soviet")]
    [InlineData("media_soviet/workshop_wip")]
    [InlineData("SOVIET64.exe")]
    public void Accepts_a_path_inside_the_game_folder(string inside)
    {
        var folder = _machine.AddStandaloneGame();

        var game = _machine.Locator.FromPath(Path.Combine(folder, inside));

        Assert.Equal(folder, game?.RootPath);
    }

    [Fact]
    public void Rejects_a_folder_that_is_not_the_game()
    {
        var other = Path.Combine(_machine.Root, "documents");
        Directory.CreateDirectory(other);

        Assert.Null(_machine.Locator.FromPath(other));
        Assert.Null(_machine.Locator.FromPath(""));
        Assert.Null(_machine.Locator.FromPath(Path.Combine(_machine.Root, "missing")));
    }

    [Fact]
    public void A_folder_inside_a_steam_library_is_recognised_as_the_steam_copy()
    {
        var folder = _machine.AddSteamGame();

        var game = _machine.Locator.FromPath(folder, StorePlatform.Standalone);

        Assert.Equal(StorePlatform.Steam, game!.Platform);
        Assert.Equal(_machine.SteamWorkshopContent, game.SteamWorkshopPath);
    }
}
