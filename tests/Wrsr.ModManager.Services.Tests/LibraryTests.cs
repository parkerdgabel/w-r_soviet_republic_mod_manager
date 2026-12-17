using System.IO.Compression;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Library;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Services.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly GameFixture _machine = new();
    private readonly ManagedLibrary _library;

    public LibraryTests() => _library = new ManagedLibrary(Path.Combine(_machine.Root, "library"));

    public void Dispose() => _machine.Dispose();

    private string Source(ulong id, string title, string folderName = "source") =>
        GameFixture.WriteMod(Path.Combine(_machine.Root, "incoming", folderName), id, title);

    [Fact]
    public void Importing_a_folder_stores_it_under_its_item_id()
    {
        var id = _library.Import(Source(3814373926, "Tram Depot"), "import");

        Assert.Equal(3814373926UL, id);
        Assert.True(File.Exists(Path.Combine(_library.ModPath(id), "workshopconfig.ini")));
        Assert.Equal([3814373926UL], _library.Ids());

        var metadata = _library.ReadMetadata(id);
        Assert.Equal("Tram Depot", metadata.Title);
        Assert.Equal("import", metadata.Source);
        Assert.Equal(76561198165729857UL, metadata.OriginalOwnerId);
        Assert.Null(metadata.WorkshopUpdatedUtc);
    }

    [Fact]
    public void Importing_keeps_the_source_unless_asked_to_move()
    {
        var source = Source(1, "Copied");
        _library.Import(source, "import");
        Assert.True(Directory.Exists(source));

        var moved = Source(2, "Moved", "other");
        _library.Import(moved, "import", move: true);
        Assert.False(Directory.Exists(moved));
        Assert.True(_library.Contains(2));
    }

    [Fact]
    public void A_mod_without_an_id_gets_one_from_the_local_range()
    {
        var folder = Path.Combine(_machine.Root, "incoming", "my-mod");
        GameFixture.Write(Path.Combine(folder, "workshopconfig.ini"), "$ITEM_TYPE WORKSHOP_ITEMTYPE_BUILDING\n$ITEM_NAME \"Home made\"\n$END\n");
        GameFixture.Write(Path.Combine(folder, "thing", "building.ini"), "x");

        var first = _library.Import(folder, "import");
        var second = _library.Import(folder, "import");

        Assert.Equal(ManagedLibrary.FirstLocalId, first);
        Assert.Equal(ManagedLibrary.FirstLocalId + 1, second);
        Assert.True(ModManagerService.IsLocalId(first));
        Assert.False(ModManagerService.IsLocalId(3814373926));
    }

    [Fact]
    public void Importing_again_replaces_the_files_and_keeps_the_original_owner()
    {
        var id = _library.Import(Source(5, "Version one"), "workshop", workshopUpdatedUtc: DateTimeOffset.UnixEpoch);
        var newer = GameFixture.WriteMod(Path.Combine(_machine.Root, "incoming", "v2"), 5, "Version two", owner: 111);
        GameFixture.Write(Path.Combine(newer, "extra.txt"), "new file");

        _library.Import(newer, "workshop", workshopUpdatedUtc: DateTimeOffset.UnixEpoch.AddDays(1));

        Assert.True(File.Exists(Path.Combine(_library.ModPath(id), "extra.txt")));
        var metadata = _library.ReadMetadata(id);
        Assert.Equal("Version two", metadata.Title);
        Assert.Equal(76561198165729857UL, metadata.OriginalOwnerId);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddDays(1), metadata.WorkshopUpdatedUtc);
    }

    [Fact]
    public void Importing_a_zip_finds_the_mod_folder_inside()
    {
        var staging = Path.Combine(_machine.Root, "zip-src");
        GameFixture.WriteMod(Path.Combine(staging, "Some Pack v1.2", "77"), 77, "Zipped");
        var zip = Path.Combine(_machine.Root, "pack.zip");
        ZipFile.CreateFromDirectory(staging, zip);

        var id = _library.ImportZip(zip);

        Assert.Equal(77UL, id);
        Assert.True(File.Exists(Path.Combine(_library.ModPath(77), "workshopconfig.ini")));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_library.RootPath), d => Path.GetFileName(d).StartsWith(".incoming", StringComparison.Ordinal));
    }

    [Fact]
    public void A_zip_that_escapes_its_folder_is_rejected_and_writes_nothing_outside()
    {
        var zip = Path.Combine(_machine.Root, "evil.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry("../../escaped.txt").Open());
            writer.Write("gotcha");
        }

        Assert.Throws<InvalidDataException>(() => _library.ImportZip(zip));
        Assert.Empty(Directory.EnumerateFiles(_machine.Root, "escaped.txt", SearchOption.AllDirectories));
        Assert.Empty(_library.Ids());
    }

    [Fact]
    public void Removing_deletes_files_and_metadata()
    {
        var id = _library.Import(Source(9, "Gone"), "import");

        _library.Remove(id);

        Assert.False(_library.Contains(id));
        Assert.Empty(_library.Ids());
        Assert.Equal("", _library.ReadMetadata(id).Title);
    }

    [Fact]
    public void Scanning_reports_every_origin()
    {
        var folder = _machine.AddSteamGame();
        var game = _machine.Locator.FindAll().Single();
        _machine.AddSubscription(100, "Subscribed", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        _library.Import(Source(200, "Managed"), "workshop", workshopUpdatedUtc: new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        GameFixture.WriteMod(Path.Combine(folder, "media_soviet", "workshop_wip", "300"), 300, "Hand copied");
        GameFixture.WriteMod(Path.Combine(folder, "media_soviet", "workshop_wip", "my_test"), 0, "Work in progress");

        var snapshot = LibraryScanner.Scan(game, _library);

        var byId = snapshot.Mods.ToDictionary(m => m.Title);
        Assert.Equal(ModOrigin.SteamSubscribed, byId["Subscribed"].Origin);
        Assert.True(byId["Subscribed"].Enabled);
        Assert.Equal(ModOrigin.Managed, byId["Managed"].Origin);
        Assert.False(byId["Managed"].Enabled);
        Assert.Equal(ModOrigin.LocalWip, byId["Hand copied"].Origin);
        Assert.True(byId["Hand copied"].Enabled);
        Assert.False(byId["Work in progress"].Enabled);
        Assert.Contains(byId["Work in progress"].Problems, p => p.Code == "FOLDER_NOT_NUMERIC");

        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), snapshot.InstalledVersions[100]);
        Assert.Equal(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), snapshot.InstalledVersions[200]);
        var foreign = Assert.Single(snapshot.Deployed);
        Assert.Equal((300UL, DeployedKind.Foreign), (foreign.ModId, foreign.Kind));
    }
}
