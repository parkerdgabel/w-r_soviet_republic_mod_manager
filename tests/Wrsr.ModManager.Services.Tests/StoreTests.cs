using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Library;
using Wrsr.ModManager.Services.Settings;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.Services.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly GameFixture _machine = new();

    public void Dispose() => _machine.Dispose();

    [Fact]
    public void Defaults_are_used_when_nothing_was_saved()
    {
        var settings = new SettingsStore(_machine.Paths).Load();

        Assert.Equal("", settings.GamePath);
        Assert.Equal(DeployMode.Link, settings.DeployMode);
        Assert.Equal(OwnerIdPolicy.Keep, settings.OwnerIdPolicy);
        Assert.True(settings.CheckUpdatesOnStart);
    }

    [Fact]
    public void Settings_round_trip()
    {
        var store = new SettingsStore(_machine.Paths);
        var settings = store.Load();
        settings.GamePath = "/games/soviet";
        settings.Platform = StorePlatform.Gog;
        settings.DeployMode = DeployMode.Copy;
        settings.OwnerIdPolicy = OwnerIdPolicy.Custom;
        settings.CustomOwnerId = 42;
        settings.SavedSearches["Big vehicles"] = "type:vehicle size:>50mb";
        settings.RememberSearch("tram");
        store.Save(settings);

        var loaded = store.Load();

        Assert.Equal(("/games/soviet", StorePlatform.Gog, DeployMode.Copy, OwnerIdPolicy.Custom, 42UL),
            (loaded.GamePath, loaded.Platform, loaded.DeployMode, loaded.OwnerIdPolicy, loaded.CustomOwnerId));
        Assert.Equal("type:vehicle size:>50mb", loaded.SavedSearches["Big vehicles"]);
        Assert.Equal(["tram"], loaded.SearchHistory);
        Assert.Contains("\"Platform\": \"Gog\"", File.ReadAllText(_machine.Paths.SettingsFile));
    }

    [Fact]
    public void A_damaged_settings_file_falls_back_to_defaults()
    {
        GameFixture.Write(_machine.Paths.SettingsFile, "{ \"GamePath\": ");

        var settings = new SettingsStore(_machine.Paths).Load();

        Assert.Equal("", settings.GamePath);
    }

    [Fact]
    public void Search_history_is_recent_first_without_duplicates_and_bounded()
    {
        var settings = new AppSettings();
        for (var i = 0; i < 30; i++)
        {
            settings.RememberSearch("query " + i);
        }

        settings.RememberSearch("query 25");
        settings.RememberSearch("  ");

        Assert.Equal(AppSettings.HistoryLimit, settings.SearchHistory.Count);
        Assert.Equal("query 25", settings.SearchHistory[0]);
        Assert.Equal("query 29", settings.SearchHistory[1]);
        Assert.Single(settings.SearchHistory, q => q == "query 25");
    }

    [Fact]
    public void The_api_key_is_not_stored_as_readable_text_and_can_be_cleared()
    {
        var store = new SettingsStore(_machine.Paths);
        var settings = store.Load();

        SettingsStore.SetSteamApiKey(settings, "0123456789ABCDEF0123456789ABCDEF");
        store.Save(settings);

        Assert.DoesNotContain("0123456789ABCDEF", File.ReadAllText(_machine.Paths.SettingsFile));
        Assert.Equal("0123456789ABCDEF0123456789ABCDEF", SettingsStore.GetSteamApiKey(store.Load()));

        SettingsStore.SetSteamApiKey(settings, "");
        Assert.Equal("", settings.ProtectedSteamApiKey);
        Assert.Equal("", SettingsStore.GetSteamApiKey(settings));
    }
}

public sealed class ProfileStoreTests : IDisposable
{
    private readonly GameFixture _machine = new();
    private readonly ProfileStore _store;

    public ProfileStoreTests() => _store = new ProfileStore(_machine.Paths.Profiles);

    public void Dispose() => _machine.Dispose();

    private static Profile Make(string name, params ulong[] mods) =>
        ProfileModule.WithMods(ProfileModule.Create(name, "about " + name, DateTimeOffset.UnixEpoch), mods, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Profiles_are_saved_listed_and_deleted()
    {
        _store.Save(Make("Vanilla+"));
        _store.Save(Make("Trams: 1960/70s?", 3, 1, 2));

        Assert.Equal(["Trams: 1960/70s?", "Vanilla+"], _store.List().Select(p => p.Name));
        Assert.Equal([1UL, 2UL, 3UL], _store.Find("trams: 1960/70S?")!.EnabledMods);
        Assert.True(_store.Delete("Vanilla+"));
        Assert.False(_store.Delete("Vanilla+"));
        Assert.Null(_store.Find("Vanilla+"));
    }

    [Fact]
    public void Saving_again_replaces_the_profile()
    {
        _store.Save(Make("Main", 1));
        _store.Save(Make("Main", 1, 2));

        Assert.Equal([1UL, 2UL], Assert.Single(_store.List()).EnabledMods);
    }

    [Fact]
    public void Profiles_can_be_shared_as_files()
    {
        var file = Path.Combine(_machine.Root, "shared", "main.wrmm-profile.json");
        _store.Export(Make("Main", 5, 6), file);
        var other = new ProfileStore(Path.Combine(_machine.Root, "other-profiles"));

        var imported = other.Import(file);

        Assert.Equal(("Main", "about Main"), (imported.Name, imported.Description));
        Assert.Equal([5UL, 6UL], other.Find("Main")!.EnabledMods);
    }

    [Fact]
    public void Importing_something_that_is_not_a_profile_fails_cleanly()
    {
        var file = Path.Combine(_machine.Root, "junk.json");
        GameFixture.Write(file, "[1, 2, 3]");

        Assert.ThrowsAny<Exception>(() => _store.Import(file));
        Assert.Empty(_store.List());
    }

    [Fact]
    public void Unreadable_profile_files_are_skipped()
    {
        _store.Save(Make("Good", 1));
        GameFixture.Write(Path.Combine(_machine.Paths.Profiles, "broken.json"), "{{{");

        Assert.Equal(["Good"], _store.List().Select(p => p.Name));
    }
}

public sealed class SaveReaderTests : IDisposable
{
    private readonly GameFixture _machine = new();

    public void Dispose() => _machine.Dispose();

    [Fact]
    public void Folder_and_zip_saves_are_read()
    {
        var folder = _machine.AddStandaloneGame();
        var game = _machine.Locator.FromPath(folder)!;
        GameFixture.WriteSave(folder, "autosave", 10, 20, 10);
        var packed = GameFixture.WriteSave(folder, "to-zip", 30);
        System.IO.Compression.ZipFile.CreateFromDirectory(packed, Path.Combine(game.SavePath, "Shared city.zip"));
        Directory.Delete(packed, recursive: true);
        Directory.CreateDirectory(Path.Combine(game.SavePath, "not-a-save"));
        File.WriteAllText(Path.Combine(game.SavePath, "notes.zip"), "not a zip");

        var saves = SaveReader.ReadAll(game).OrderBy(s => s.Name).ToList();

        Assert.Equal(["autosave", "Shared city"], saves.Select(s => s.Name));
        Assert.Equal([10UL, 20UL], saves[0].RequiredMods.Order());
        Assert.Equal([30UL], saves[1].RequiredMods);
    }

    [Fact]
    public void A_game_without_saves_has_none()
    {
        var game = _machine.Locator.FromPath(_machine.AddStandaloneGame())!;
        Directory.Delete(game.SavePath);

        Assert.Empty(SaveReader.ReadAll(game));
    }
}
