using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Library;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Services.Tests;

public sealed class DeploymentTests : IDisposable
{
    private readonly GameFixture _machine = new();
    private readonly ManagedLibrary _library;
    private readonly GameInstall _game;
    private readonly DeploymentExecutor _executor;

    public DeploymentTests()
    {
        _game = _machine.Locator.FromPath(_machine.AddStandaloneGame())!;
        _library = new ManagedLibrary(Path.Combine(_machine.Root, "library"));
        _executor = new DeploymentExecutor(_game, _library);
        _library.Import(GameFixture.WriteMod(Path.Combine(_machine.Root, "src", "10"), 10, "Ten"), "import");
        _library.Import(GameFixture.WriteMod(Path.Combine(_machine.Root, "src", "20"), 20, "Twenty"), "import");
    }

    public void Dispose() => _machine.Dispose();

    private string Wip(ulong id) => Path.Combine(_game.WorkshopWipPath, id.ToString());

    private IReadOnlyList<DeployOutcome> Apply(DeployMode mode, params ulong[] desired) =>
        _executor.Apply(
            Deployment.Plan(_library.Ids(), LibraryScanner.InspectDeployed(_game, _library), desired, mode, []),
            DeployOptions.KeepOwner);

    [Fact]
    public void Linking_makes_the_mod_visible_to_the_game_without_copying_it()
    {
        var outcome = Assert.Single(Apply(DeployMode.Link, 10));

        Assert.True(outcome.Success, outcome.Message);
        Assert.True(File.Exists(Path.Combine(Wip(10), "workshopconfig.ini")));
        Assert.True(DirectoryLink.IsLink(Wip(10)));
        Assert.Equal(DeployedKind.Link, LibraryScanner.InspectDeployed(_game, _library).Single().Kind);
        Assert.True(LibraryScanner.Scan(_game, _library).Mods.Single(m => m.Id == 10).Enabled);
    }

    [Fact]
    public void Disabling_removes_the_link_and_keeps_the_library_copy()
    {
        Apply(DeployMode.Link, 10, 20);

        var outcomes = Apply(DeployMode.Link, 20);

        Assert.All(outcomes, o => Assert.True(o.Success, o.Message));
        Assert.False(Directory.Exists(Wip(10)));
        Assert.True(Directory.Exists(Wip(20)));
        Assert.True(File.Exists(Path.Combine(_library.ModPath(10), "workshopconfig.ini")));
    }

    [Fact]
    public void Copy_mode_writes_real_files_with_the_manager_marker()
    {
        Apply(DeployMode.Copy, 10);

        Assert.False(DirectoryLink.IsLink(Wip(10)));
        Assert.True(File.Exists(Path.Combine(Wip(10), Deployment.MarkerFileName)));
        Assert.Equal(DeployedKind.Copy, LibraryScanner.InspectDeployed(_game, _library).Single().Kind);

        // The marker is bookkeeping, not part of the mod.
        Assert.DoesNotContain(ModFolderReader.Read(Wip(10)).Files, f => f.RelativePath == Deployment.MarkerFileName);
    }

    [Fact]
    public void Switching_modes_redeploys()
    {
        Apply(DeployMode.Link, 10);

        var outcome = Assert.Single(Apply(DeployMode.Copy, 10));

        Assert.IsType<DeployOp.Redeploy>(outcome.Operation);
        Assert.True(outcome.Success, outcome.Message);
        Assert.False(DirectoryLink.IsLink(Wip(10)));
        Assert.True(File.Exists(Path.Combine(_library.ModPath(10), "workshopconfig.ini")));
    }

    [Fact]
    public void A_folder_someone_else_put_there_is_never_touched()
    {
        GameFixture.WriteMod(Wip(10), 10, "Hand copied version");

        var outcomes = Apply(DeployMode.Link, 10);
        var afterDisableAll = Apply(DeployMode.Link);

        Assert.IsType<DeployOp.Blocked>(Assert.Single(outcomes).Operation);
        Assert.Empty(afterDisableAll);
        Assert.Contains("Hand copied version", File.ReadAllText(Path.Combine(Wip(10), "workshopconfig.ini")));
    }

    [Fact]
    public void A_dry_run_changes_nothing()
    {
        var plan = Deployment.Plan(_library.Ids(), [], [10UL, 20UL], DeployMode.Link, []);

        var outcomes = _executor.Apply(plan, DeployOptions.KeepOwner, dryRun: true);

        Assert.Equal(2, outcomes.Count);
        Assert.All(outcomes, o => Assert.StartsWith("Would ", o.Message));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_game.WorkshopWipPath));
    }

    [Fact]
    public void The_owner_id_can_be_rewritten_on_deployment_and_restored()
    {
        var plan = Deployment.Plan(_library.Ids(), [], [10UL], DeployMode.Link, []);
        _executor.Apply(plan, new DeployOptions(OwnerIdPolicy.LocalSteamUser, GameFixture.LocalSteamUser, 0));

        var deployed = WorkshopConfigModule.Parse(File.ReadAllText(Path.Combine(Wip(10), "workshopconfig.ini")));
        Assert.Equal(GameFixture.LocalSteamUser, deployed.OwnerId);
        Assert.Equal("Ten", deployed.Name);

        Apply(DeployMode.Link);
        Apply(DeployMode.Link, 10);

        var restored = WorkshopConfigModule.Parse(File.ReadAllText(Path.Combine(Wip(10), "workshopconfig.ini")));
        Assert.Equal(76561198165729857UL, restored.OwnerId);
    }

    [Fact]
    public void Removing_a_link_never_deletes_the_files_it_points_to()
    {
        Apply(DeployMode.Link, 10);

        DirectoryLink.Remove(Wip(10));

        Assert.False(Directory.Exists(Wip(10)));
        Assert.Equal(3, Directory.EnumerateFiles(_library.ModPath(10), "*", SearchOption.AllDirectories).Count());
    }

    [Fact]
    public void Junctions_work_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory junctions exist only on Windows.");

        var link = Path.Combine(_machine.Root, "junction");
        DirectoryLink.Create(link, _library.ModPath(10));

        Assert.True(DirectoryLink.IsLink(link));
        Assert.True(File.Exists(Path.Combine(link, "workshopconfig.ini")));
        Assert.Equal(Path.GetFullPath(_library.ModPath(10)), Path.GetFullPath(DirectoryLink.GetTarget(link)!), ignoreCase: true);

        DirectoryLink.Remove(link);
        Assert.False(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(_library.ModPath(10), "workshopconfig.ini")));
    }
}
