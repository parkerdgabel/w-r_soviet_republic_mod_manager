using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Settings;

namespace Wrsr.ModManager.ViewModels;

/// <summary>A copy of the game the user can pick.</summary>
/// <param name="Install">The detected copy.</param>
public sealed record GameChoiceViewModel(GameInstall Install)
{
    /// <summary>"Steam", "GOG", "Epic Games" or "Standalone folder".</summary>
    public string PlatformName => PlatformNames.Of(Install.Platform);

    /// <summary>The game's folder.</summary>
    public string Path => Install.RootPath;

    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"{PlatformName} copy in {Path}";
}

/// <summary>Display names of the stores.</summary>
public static class PlatformNames
{
    /// <summary>The name shown for a store.</summary>
    public static string Of(StorePlatform platform) => platform switch
    {
        StorePlatform.Steam => "Steam",
        StorePlatform.Gog => "GOG",
        StorePlatform.Epic => "Epic Games",
        _ => "Standalone folder",
    };
}

/// <summary>The Settings page.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ManagerSession _session;
    private bool _loading;

    /// <summary>Creates the Settings page model.</summary>
    public SettingsViewModel(ManagerSession session)
    {
        _session = session;
        Reload();
    }

    /// <summary>Raised when the theme setting changes, with "system", "light" or "dark".</summary>
    public event EventHandler<string>? ThemeChanged;

    /// <summary>Copies of the game found on this computer.</summary>
    public ObservableCollection<GameChoiceViewModel> DetectedGames { get; } = [];

    /// <summary>The names offered for <see cref="DeployModeIndex"/>.</summary>
    public IReadOnlyList<string> DeployModes { get; } = ["Link (no extra disk space)", "Copy (works on every drive)"];

    /// <summary>The names offered for <see cref="OwnerIdPolicyIndex"/>.</summary>
    public IReadOnlyList<string> OwnerIdPolicies { get; } = ["Keep the author's id", "Use my Steam id", "Use a custom id"];

    /// <summary>The names offered for <see cref="ThemeIndex"/>.</summary>
    public IReadOnlyList<string> Themes { get; } = ["Use system setting", "Light", "Dark"];

    /// <summary>Folder of the selected game copy, or an empty string.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGame))]
    public partial string GamePath { get; set; } = "";

    /// <summary>Store the selected copy came from.</summary>
    [ObservableProperty]
    public partial string GamePlatform { get; set; } = "";

    /// <summary>Where enabled mods are linked or copied to.</summary>
    [ObservableProperty]
    public partial string WorkshopWipPath { get; set; } = "";

    /// <summary>The folder that holds managed mods.</summary>
    [ObservableProperty]
    public partial string LibraryPath { get; set; } = "";

    /// <summary>0 = link, 1 = copy.</summary>
    [ObservableProperty]
    public partial int DeployModeIndex { get; set; }

    /// <summary>0 = keep, 1 = local Steam user, 2 = custom.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesCustomOwnerId))]
    public partial int OwnerIdPolicyIndex { get; set; }

    /// <summary>The custom owner id as typed.</summary>
    [ObservableProperty]
    public partial string CustomOwnerId { get; set; } = "";

    /// <summary>Explains a rejected <see cref="CustomOwnerId"/>; empty when it is fine.</summary>
    [ObservableProperty]
    public partial string CustomOwnerIdError { get; set; } = "";

    /// <summary>The SteamID found on this computer, for the "use my Steam id" choice.</summary>
    [ObservableProperty]
    public partial string LocalSteamUser { get; set; } = "";

    /// <summary>True when a Steam Web API key is stored.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ApiKeyStatus))]
    public partial bool HasApiKey { get; set; }

    /// <summary>True when SteamCMD has been downloaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SteamCmdStatus))]
    public partial bool IsSteamCmdInstalled { get; set; }

    /// <summary>Steam account SteamCMD signs in with; empty for anonymous.</summary>
    [ObservableProperty]
    public partial string SteamCmdUser { get; set; } = "";

    /// <summary>0 = system, 1 = light, 2 = dark.</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    /// <summary>Whether to look for mod updates when the app starts.</summary>
    [ObservableProperty]
    public partial bool CheckUpdatesOnStart { get; set; }

    /// <summary>True when a game copy is selected.</summary>
    public bool HasGame => GamePath.Length > 0;

    /// <summary>True when the custom owner id box applies.</summary>
    public bool UsesCustomOwnerId => OwnerIdPolicyIndex == (int)OwnerIdPolicy.Custom;

    /// <summary>"A key is stored" or an explanation of what the key is for.</summary>
    public string ApiKeyStatus => HasApiKey
        ? "A key is stored. Workshop searches use Steam's catalogue API."
        : "No key. Workshop searches read Steam's public pages, which works without an account.";

    /// <summary>Where SteamCMD is, or that it will be downloaded on first use.</summary>
    public string SteamCmdStatus => IsSteamCmdInstalled
        ? $"Installed in {_session.Manager.Paths.SteamCmd}"
        : "Not installed yet. It is downloaded from Valve the first time a mod is installed.";

    /// <summary>The folder that holds settings, profiles, the cache and SteamCMD.</summary>
    public string DataFolder => _session.Manager.Paths.Root;

    /// <summary>The app's version.</summary>
    public string Version { get; } = typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>Rereads everything from the manager.</summary>
    public void Reload()
    {
        var manager = _session.Manager;
        var settings = manager.Settings;
        _loading = true;
        try
        {
            GamePath = manager.Game?.RootPath ?? "";
            GamePlatform = manager.Game is { } game ? PlatformNames.Of(game.Platform) : "";
            WorkshopWipPath = manager.Game?.WorkshopWipPath ?? "";
            LibraryPath = manager.Library.RootPath;
            DeployModeIndex = (int)settings.DeployMode;
            OwnerIdPolicyIndex = (int)settings.OwnerIdPolicy;
            CustomOwnerId = settings.CustomOwnerId == 0 ? "" : settings.CustomOwnerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            CustomOwnerIdError = "";
            LocalSteamUser = manager.State.LocalSteamUser == 0 ? "not found on this computer" : manager.State.LocalSteamUser.ToString(System.Globalization.CultureInfo.InvariantCulture);
            HasApiKey = SettingsStore.GetSteamApiKey(settings).Length > 0;
            IsSteamCmdInstalled = manager.SteamCmd.IsInstalled;
            SteamCmdUser = settings.SteamCmdUser;
            ThemeIndex = settings.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
            CheckUpdatesOnStart = settings.CheckUpdatesOnStart;
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Looks for copies of the game again.</summary>
    [RelayCommand]
    public async Task DetectGamesAsync()
    {
        var games = await _session.RunBackgroundAsync("Looking for the game…", () => _session.Manager.DetectGames(), []).ConfigureAwait(true);
        DetectedGames.Clear();
        foreach (var game in games)
        {
            DetectedGames.Add(new GameChoiceViewModel(game));
        }

        if (games.Count == 0)
        {
            _session.Notify(NotificationKind.Info, "No copy of the game was found automatically", "Use “Choose folder” and pick the folder that contains SOVIET64.exe.");
        }
    }

    /// <summary>Switches to a detected copy.</summary>
    [RelayCommand]
    public Task UseGameAsync(GameChoiceViewModel? choice) =>
        choice is null ? Task.CompletedTask : SwitchGameAsync(choice.Install.RootPath, choice.Install.Platform);

    /// <summary>Lets the user pick the game folder by hand.</summary>
    [RelayCommand]
    public async Task ChooseGameFolderAsync()
    {
        var folder = await _session.Picker.PickFolderAsync().ConfigureAwait(true);
        if (folder is not null)
        {
            await SwitchGameAsync(folder, null).ConfigureAwait(true);
        }
    }

    /// <summary>Moves the managed library to another folder setting. Existing mods are not moved.</summary>
    [RelayCommand]
    public async Task ChooseLibraryFolderAsync()
    {
        var folder = await _session.Picker.PickFolderAsync().ConfigureAwait(true);
        if (folder is null || string.Equals(Path.GetFullPath(folder), LibraryPath, StringComparison.Ordinal))
        {
            return;
        }

        var manager = _session.Manager;
        var enabled = manager.EnabledMods().Count;
        var message = "New downloads will be stored in the folder you picked. Mods already in the current library folder are not moved; move their folders yourself if you want to keep them."
                      + (enabled > 0 ? $" The {enabled} mod(s) enabled now will be disabled first so that no broken links stay behind in the game folder." : "");
        if (!await _session.Dialogs.ConfirmAsync("Use a different library folder?", message, "Change folder").ConfigureAwait(true))
        {
            return;
        }

        await _session.RunBackgroundAsync("Switching the library folder…", () =>
        {
            if (enabled > 0)
            {
                manager.SetEnabled(manager.EnabledMods(), false);
            }

            manager.Settings.LibraryPath = Path.GetFullPath(folder);
            manager.SaveSettings();
            manager.Refresh();
        }).ConfigureAwait(true);
        Reload();
    }

    /// <summary>Opens the library folder in the file manager.</summary>
    [RelayCommand]
    public void OpenLibraryFolder()
    {
        Directory.CreateDirectory(LibraryPath);
        _session.Launcher.OpenFolder(LibraryPath);
    }

    /// <summary>Opens the game's folder in the file manager.</summary>
    [RelayCommand]
    public void OpenGameFolder()
    {
        if (HasGame)
        {
            _session.Launcher.OpenFolder(GamePath);
        }
    }

    /// <summary>Opens the data folder in the file manager.</summary>
    [RelayCommand]
    public void OpenDataFolder() => _session.Launcher.OpenFolder(DataFolder);

    /// <summary>Asks for a Steam Web API key and stores it.</summary>
    [RelayCommand]
    public async Task SetApiKeyAsync()
    {
        var key = await _session.Dialogs.PromptAsync("Steam Web API key", "Paste the 32-character key from steamcommunity.com/dev/apikey").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        SettingsStore.SetSteamApiKey(_session.Manager.Settings, key.Trim());
        _session.Manager.SaveSettings();
        HasApiKey = true;
    }

    /// <summary>Forgets the stored Steam Web API key.</summary>
    [RelayCommand]
    public void ClearApiKey()
    {
        SettingsStore.SetSteamApiKey(_session.Manager.Settings, "");
        _session.Manager.SaveSettings();
        HasApiKey = false;
    }

    /// <summary>Opens the page where Steam hands out Web API keys.</summary>
    [RelayCommand]
    public void OpenApiKeyPage() => _session.Launcher.OpenUrl("https://steamcommunity.com/dev/apikey");

    /// <summary>Downloads SteamCMD now instead of on first use.</summary>
    [RelayCommand]
    public async Task SetupSteamCmdAsync()
    {
        var done = await _session.RunAsync(
            "Downloading SteamCMD from Valve…",
            async () =>
            {
                await _session.Manager.SteamCmd.EnsureInstalledAsync().ConfigureAwait(false);
                return true;
            },
            false).ConfigureAwait(true);

        IsSteamCmdInstalled = _session.Manager.SteamCmd.IsInstalled;
        if (done)
        {
            _session.Notify(NotificationKind.Success, "SteamCMD is ready");
        }
    }

    /// <summary>
    /// Opens SteamCMD in a console window so the user can sign in. The password is typed into
    /// SteamCMD, never into this app.
    /// </summary>
    [RelayCommand]
    public async Task SignInToSteamCmdAsync()
    {
        var user = SteamCmdUser.Trim();
        if (user.Length == 0)
        {
            _session.Notify(NotificationKind.Info, "Enter your Steam account name first", "Leave it empty to keep downloading anonymously, which works for most mods.");
            return;
        }

        if (!IsSteamCmdInstalled)
        {
            await SetupSteamCmdAsync().ConfigureAwait(true);
            if (!IsSteamCmdInstalled)
            {
                return;
            }
        }

        if (!_session.Launcher.RunInConsole(_session.Manager.SteamCmd.CreateLoginCommand(user)))
        {
            _session.Notify(NotificationKind.Error, "SteamCMD could not be started", $"Run it yourself from {_session.Manager.Paths.SteamCmd} with: +login {user} +quit");
        }
    }

    partial void OnDeployModeIndexChanged(int value) => Change(s => s.DeployMode = (DeployMode)Math.Clamp(value, 0, 1));

    partial void OnOwnerIdPolicyIndexChanged(int value) => Change(s => s.OwnerIdPolicy = (OwnerIdPolicy)Math.Clamp(value, 0, 2));

    partial void OnCustomOwnerIdChanged(string value)
    {
        var text = value.Trim();
        if (text.Length == 0)
        {
            CustomOwnerIdError = "";
            Change(s => s.CustomOwnerId = 0);
        }
        else if (ulong.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
        {
            CustomOwnerIdError = "";
            Change(s => s.CustomOwnerId = id);
        }
        else
        {
            CustomOwnerIdError = "A SteamID64 is a number of 17 digits, for example 76561198000000000.";
        }
    }

    partial void OnSteamCmdUserChanged(string value) => Change(s => s.SteamCmdUser = value.Trim());

    partial void OnCheckUpdatesOnStartChanged(bool value) => Change(s => s.CheckUpdatesOnStart = value);

    partial void OnThemeIndexChanged(int value)
    {
        var theme = value switch { 1 => "light", 2 => "dark", _ => "system" };
        Change(s => s.Theme = theme);
        if (!_loading)
        {
            ThemeChanged?.Invoke(this, theme);
        }
    }

    private void Change(Action<AppSettings> change)
    {
        if (_loading)
        {
            return;
        }

        change(_session.Manager.Settings);
        _session.Manager.SaveSettings();
    }

    private async Task SwitchGameAsync(string path, StorePlatform? platform)
    {
        var game = await _session.RunBackgroundAsync("Reading the game folder…", () => _session.Manager.UseGame(path, platform), null!).ConfigureAwait(true);
        if (game is not null)
        {
            Reload();
            _session.Notify(NotificationKind.Success, $"Using the {PlatformNames.Of(game.Platform)} copy", game.RootPath);
        }
    }
}

/// <summary>The first-run page: find the game before anything else.</summary>
public sealed partial class FirstRunViewModel : ObservableObject
{
    private readonly ManagerSession _session;

    /// <summary>Creates the first-run model.</summary>
    public FirstRunViewModel(ManagerSession session) => _session = session;

    /// <summary>Raised once a game copy has been chosen.</summary>
    public event EventHandler? Completed;

    /// <summary>Copies of the game found on this computer.</summary>
    public ObservableCollection<GameChoiceViewModel> Games { get; } = [];

    /// <summary>The copy the user picked from <see cref="Games"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanContinue))]
    public partial GameChoiceViewModel? SelectedGame { get; set; }

    /// <summary>True while the computer is being searched.</summary>
    [ObservableProperty]
    public partial bool IsSearching { get; set; }

    /// <summary>True when the search found nothing.</summary>
    [ObservableProperty]
    public partial bool FoundNothing { get; set; }

    /// <summary>Why the last chosen folder was rejected; empty when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string Error { get; set; } = "";

    /// <summary>True when "Continue" can be pressed.</summary>
    public bool CanContinue => SelectedGame is not null;

    /// <summary>Looks for Steam, GOG, Epic and standalone copies.</summary>
    [RelayCommand]
    public async Task DetectAsync()
    {
        IsSearching = true;
        Error = "";
        var games = await _session.RunBackgroundAsync("Looking for the game…", () => _session.Manager.DetectGames(), []).ConfigureAwait(true);
        Games.Clear();
        foreach (var game in games)
        {
            Games.Add(new GameChoiceViewModel(game));
        }

        SelectedGame = Games.FirstOrDefault();
        FoundNothing = Games.Count == 0;
        IsSearching = false;
    }

    /// <summary>Lets the user point at the game folder.</summary>
    [RelayCommand]
    public async Task BrowseAsync()
    {
        var folder = await _session.Picker.PickFolderAsync().ConfigureAwait(true);
        if (folder is not null)
        {
            Use(folder, null);
        }
    }

    /// <summary>Accepts the selected copy.</summary>
    [RelayCommand]
    public void Continue()
    {
        if (SelectedGame is { } choice)
        {
            Use(choice.Install.RootPath, choice.Install.Platform);
        }
    }

    private void Use(string path, StorePlatform? platform)
    {
        try
        {
            _session.Manager.UseGame(path, platform);
            Error = "";
            Completed?.Invoke(this, EventArgs.Empty);
        }
        catch (ModManagerException ex)
        {
            Error = ex.Message;
        }
    }
}
