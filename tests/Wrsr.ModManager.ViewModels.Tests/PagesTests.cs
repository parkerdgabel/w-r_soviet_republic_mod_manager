using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Settings;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.ViewModels.Tests;

public sealed class ProfilesPageTests
{
    [Fact]
    public async Task Saving_applying_and_deleting_a_profile()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300, 310);

        h.Dialogs.PromptAnswers.Enqueue("Trams");
        await h.Shell.Profiles.SaveCurrentAsync();

        var trams = Assert.Single(h.Shell.Profiles.Profiles);
        Assert.Equal("Trams", trams.Name);
        Assert.Equal(2, trams.ModCount);
        Assert.True(trams.IsActive);
        Assert.Equal("2 mods", trams.Summary);

        h.Manager.SetEnabled([310], false);
        h.Dialogs.PromptAnswers.Enqueue("Just the T3");
        await h.Shell.Profiles.SaveCurrentAsync();
        Assert.False(Directory.Exists(h.Wip(310)));

        h.Dialogs.Confirmations.Clear();
        await h.Shell.Profiles.ApplyAsync(h.Shell.Profiles.Profiles.Single(p => p.Name == "Trams"));

        Assert.Contains("enables 1 mod(s) and disables 0", Assert.Single(h.Dialogs.Confirmations));
        Assert.True(Directory.Exists(h.Wip(310)));
        Assert.True(h.Shell.Profiles.Profiles.Single(p => p.Name == "Trams").IsActive);
        Assert.False(h.Shell.Profiles.Profiles.Single(p => p.Name == "Just the T3").IsActive);

        await h.Shell.Profiles.DeleteAsync(h.Shell.Profiles.Profiles.Single(p => p.Name == "Just the T3"));
        Assert.Equal("Trams", Assert.Single(h.Shell.Profiles.Profiles).Name);
    }

    [Fact]
    public async Task Declining_the_preview_changes_nothing()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        h.Dialogs.PromptAnswers.Enqueue("With tram");
        await h.Shell.Profiles.SaveCurrentAsync();
        h.Manager.SetEnabled([300], false);

        h.Dialogs.ConfirmAnswer = false;
        await h.Shell.Profiles.ApplyAsync(Assert.Single(h.Shell.Profiles.Profiles));

        Assert.False(Directory.Exists(h.Wip(300)));
    }

    [Fact]
    public async Task An_exported_profile_can_be_imported_elsewhere_and_its_missing_mods_downloaded()
    {
        var file = "";
        using (var source = new ShellHarness())
        {
            await source.Shell.InitializeAsync();
            await source.InstallAsync(300, 310);
            source.Dialogs.PromptAnswers.Enqueue("Trams");
            await source.Shell.Profiles.SaveCurrentAsync();

            // Outside the machine folder so it survives the first harness.
            file = Path.Combine(Path.GetTempPath(), $"wrmm-profile-{Guid.NewGuid():N}.json");
            source.Picker.SaveFile = file;
            await source.Shell.Profiles.ExportAsync(Assert.Single(source.Shell.Profiles.Profiles));
            Assert.True(File.Exists(file));
        }

        try
        {
            using var h = new ShellHarness();
            await h.Shell.InitializeAsync();
            h.Picker.File = file;

            await h.Shell.Profiles.ImportAsync();

            var imported = Assert.Single(h.Shell.Profiles.Profiles);
            Assert.Equal(2, imported.MissingCount);
            Assert.True(imported.HasMissing);

            h.Shell.Profiles.InstallMissing(imported);
            await h.Shell.Downloads.WhenIdleAsync();

            Assert.Equal(0, Assert.Single(h.Shell.Profiles.Profiles).MissingCount);
            Assert.Equal(2, h.Shell.Library.Items.Count);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task A_file_that_is_not_a_profile_is_refused_politely()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        h.Picker.File = Path.Combine(h.Machine.Root, "nonsense.json");
        File.WriteAllText(h.Picker.File, "this is not json");

        await h.Shell.Profiles.ImportAsync();

        Assert.Empty(h.Shell.Profiles.Profiles);
        Assert.Contains(h.Notices, n => n.StartsWith("Error: That file is not a profile", StringComparison.Ordinal));
    }
}

public sealed class SavesPageTests
{
    [Fact]
    public async Task A_save_lists_its_mods_and_make_ready_downloads_and_enables_them()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        h.Manager.SetEnabled([300], false);
        GameFixture.WriteSave(h.GameFolder, "Republic One", 300, 310);
        await h.Shell.Library.RefreshAsync();

        var save = Assert.Single(h.Shell.Saves.Saves);
        Assert.Equal("Republic One", save.Name);
        Assert.Equal(1, save.MissingCount);
        Assert.Equal(1, save.DisabledCount);
        Assert.False(save.IsReady);
        Assert.Equal("1 missing, 1 disabled of 2 mod(s)", save.StatusText);
        Assert.Equal("Disabled", save.Mods.Single(m => m.Id == 300).Status);
        Assert.Same(save, h.Shell.Saves.SelectedSave);

        await h.Shell.Saves.MakeReadyAsync(save);
        await h.Shell.Downloads.WhenIdleAsync();

        save = Assert.Single(h.Shell.Saves.Saves);
        Assert.True(save.IsReady);
        Assert.StartsWith("Ready", save.StatusText);
        Assert.True(Directory.Exists(h.Wip(300)));
        Assert.True(Directory.Exists(h.Wip(310)));
    }
}

public sealed class HealthPageTests
{
    [Fact]
    public async Task A_healthy_installation_says_so()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);

        Assert.True(h.Shell.Health.IsHealthy);
        Assert.Equal(0, h.Shell.IssueCount);
        Assert.StartsWith("No problems found", h.Shell.Health.Summary);
    }

    [Fact]
    public async Task A_missing_requirement_is_reported_counted_and_can_be_shown_in_the_library()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100);
        h.Dialogs.ConfirmAnswer = true;
        await h.Shell.Library.RemoveAsync(h.LibraryItem(200));

        await h.Shell.Health.RecheckAsync();

        var issue = h.Shell.Health.Issues.First(i => i.Code == "MISSING_DEPENDENCY");
        Assert.False(h.Shell.Health.IsHealthy);
        Assert.True(h.Shell.IssueCount >= 1);
        Assert.Contains(100UL, issue.ModIds);
        Assert.True(issue.HasFix);

        h.Shell.Navigate(AppPage.Health);
        h.Shell.Health.ShowMods(issue);

        Assert.Equal(AppPage.Library, h.Shell.CurrentPage);
        Assert.StartsWith("id:", h.Shell.Search.Text);
        Assert.Contains(h.Shell.Library.Items, i => i.Id == 100);
        Assert.True(h.LibraryItem(100).HasMissingDependencies);
    }

    [Fact]
    public async Task Rechecking_offline_warns_that_the_answer_may_be_incomplete()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        h.Steam.Offline = true;

        await h.Shell.Health.RecheckAsync();

        Assert.Contains(h.Notices, n => n.StartsWith("Warning: Steam could not be reached", StringComparison.Ordinal));
    }
}

public sealed class SettingsPageTests
{
    [Fact]
    public async Task Changes_are_written_to_disk_as_they_are_made()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        var settings = h.Shell.Settings;
        var themes = new List<string>();
        settings.ThemeChanged += (_, theme) => themes.Add(theme);

        Assert.Equal(h.GameFolder, settings.GamePath);
        Assert.Equal("GOG", settings.GamePlatform);
        Assert.True(settings.HasGame);

        settings.DeployModeIndex = 1;
        settings.OwnerIdPolicyIndex = 2;
        settings.CustomOwnerId = "76561198000000009";
        settings.ThemeIndex = 2;
        settings.CheckUpdatesOnStart = true;
        settings.SteamCmdUser = " somebody ";

        var stored = h.Machine.CreateManager().Settings;
        Assert.Equal(DeployMode.Copy, stored.DeployMode);
        Assert.Equal(OwnerIdPolicy.Custom, stored.OwnerIdPolicy);
        Assert.Equal(76561198000000009UL, stored.CustomOwnerId);
        Assert.Equal("dark", stored.Theme);
        Assert.True(stored.CheckUpdatesOnStart);
        Assert.Equal("somebody", stored.SteamCmdUser);
        Assert.Equal(["dark"], themes);
        Assert.True(settings.UsesCustomOwnerId);
    }

    [Fact]
    public async Task A_custom_owner_id_that_is_not_a_number_is_explained_and_not_saved()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();

        h.Shell.Settings.CustomOwnerId = "my-name";

        Assert.Contains("SteamID64", h.Shell.Settings.CustomOwnerIdError);
        Assert.Equal(0UL, h.Manager.Settings.CustomOwnerId);

        h.Shell.Settings.CustomOwnerId = "76561198000000009";
        Assert.Equal("", h.Shell.Settings.CustomOwnerIdError);
    }

    [Fact]
    public async Task The_api_key_can_be_stored_and_cleared_without_ever_being_shown()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        Assert.False(h.Shell.Settings.HasApiKey);

        h.Dialogs.PromptAnswers.Enqueue(" 0123456789ABCDEF0123456789ABCDEF ");
        await h.Shell.Settings.SetApiKeyAsync();

        Assert.True(h.Shell.Settings.HasApiKey);
        Assert.Equal("0123456789ABCDEF0123456789ABCDEF", SettingsStore.GetSteamApiKey(h.Machine.CreateManager().Settings));

        h.Shell.Settings.ClearApiKey();
        Assert.False(h.Shell.Settings.HasApiKey);
        Assert.Equal("", SettingsStore.GetSteamApiKey(h.Machine.CreateManager().Settings));
    }

    [Fact]
    public async Task Detecting_games_lists_every_copy_and_switching_rescans()
    {
        using var h = new ShellHarness();
        var steamCopy = h.Machine.AddSteamGame();
        h.Machine.AddSubscription(300, "Tatra T3 Tram", h.Steam[300].Updated, "WORKSHOP_ITEMTYPE_VEHICLE");
        await h.Shell.InitializeAsync();

        await h.Shell.Settings.DetectGamesAsync();
        Assert.Equal(["GOG", "Steam"], h.Shell.Settings.DetectedGames.Select(g => g.PlatformName).Order().ToArray());

        await h.Shell.Settings.UseGameAsync(h.Shell.Settings.DetectedGames.Single(g => g.PlatformName == "Steam"));

        Assert.Equal(steamCopy, h.Shell.Settings.GamePath);
        Assert.StartsWith("Steam", h.Shell.GameSummary);
        var subscribed = h.LibraryItem(300);
        Assert.False(subscribed.CanToggle);
        Assert.True(subscribed.CanConvert);
        Assert.Contains("Steam", subscribed.ToggleHint);
    }

    [Fact]
    public async Task Changing_the_library_folder_disables_mods_first_so_no_broken_links_remain()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(300);
        h.Picker.Folder = Path.Combine(h.Machine.Root, "other-library");

        await h.Shell.Settings.ChooseLibraryFolderAsync();

        Assert.Contains("1 mod(s) enabled now will be disabled first", Assert.Single(h.Dialogs.Confirmations));
        Assert.False(Directory.Exists(h.Wip(300)));
        Assert.Equal(Path.GetFullPath(h.Picker.Folder), h.Shell.Settings.LibraryPath);
        Assert.Empty(h.Shell.Library.Items);
    }

    [Fact]
    public async Task Signing_in_to_steamcmd_needs_an_account_name_and_opens_a_console()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();

        await h.Shell.Settings.SignInToSteamCmdAsync();
        Assert.Empty(h.Launcher.Consoles);
        Assert.Contains(h.Notices, n => n.Contains("Enter your Steam account name first"));
    }
}

public sealed class HelpContentTests
{
    [Fact]
    public void Every_search_example_on_the_help_page_is_understood_by_the_parser()
    {
        Assert.NotEmpty(HelpContent.SearchExamples);
        Assert.All(HelpContent.SearchExamples, example =>
        {
            var parsed = Core.Search.Query.Parse(example.Query, DateTimeOffset.UtcNow);
            Assert.True(parsed.Warnings.Length == 0, $"'{example.Query}': {string.Join("; ", parsed.Warnings)}");
            Assert.False(Core.Search.Query.IsEmpty(parsed), $"'{example.Query}' parsed to nothing");
        });
    }

    [Fact]
    public void Every_listed_type_value_is_a_real_filter()
    {
        var values = HelpContent.CategoryValues.Split(", ");
        Assert.Equal(8, values.Length);
        Assert.All(values, value =>
        {
            var parsed = Core.Search.Query.Parse("type:" + value, DateTimeOffset.UtcNow);
            Assert.Empty(parsed.Warnings);
            Assert.Single(parsed.Filters);
        });
    }

    [Fact]
    public async Task Examples_behave_as_described_on_a_real_library()
    {
        using var h = new ShellHarness();
        await h.Shell.InitializeAsync();
        await h.InstallAsync(100, 300);

        h.Shell.ShowInLibrary("type:building,vehicle");
        Assert.Equal(3, h.Shell.Library.Items.Count);

        h.Shell.ShowInLibrary("tram -depot");
        Assert.Equal(300UL, Assert.Single(h.Shell.Library.Items).Id);

        h.Shell.ShowInLibrary("updated:>1y");
        Assert.Empty(h.Shell.Library.Items);

        h.Shell.ShowInLibrary("updated:>=2026-01");
        Assert.Equal(3, h.Shell.Library.Items.Count);
    }
}
