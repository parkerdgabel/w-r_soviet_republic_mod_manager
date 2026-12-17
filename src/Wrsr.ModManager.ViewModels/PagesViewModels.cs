using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.ViewModels;

/// <summary>One profile in the list.</summary>
/// <param name="Name">The profile's name.</param>
/// <param name="Description">The user's note.</param>
/// <param name="ModCount">Number of mods it enables.</param>
/// <param name="MissingCount">How many of them are no longer in the library.</param>
/// <param name="IsActive">True for the profile applied last.</param>
/// <param name="ModTitles">Titles of the first few mods, for a preview.</param>
public sealed record ProfileItemViewModel(string Name, string Description, int ModCount, int MissingCount, bool IsActive, string ModTitles)
{
    /// <summary>"12 mods" or "12 mods, 2 missing".</summary>
    public string Summary => $"{ModCount} mod{(ModCount == 1 ? "" : "s")}" + (MissingCount > 0 ? $", {MissingCount} not in the library" : "");

    /// <summary>True when some of the profile's mods are not in the library.</summary>
    public bool HasMissing => MissingCount > 0;

    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"Profile {Name}, {Summary}{(IsActive ? ", active" : "")}";
}

/// <summary>The Profiles page: named sets of enabled mods.</summary>
public sealed partial class ProfilesViewModel : ObservableObject
{
    private readonly ManagerSession _session;
    private readonly DownloadsViewModel _downloads;

    /// <summary>Creates the Profiles page model.</summary>
    public ProfilesViewModel(ManagerSession session, DownloadsViewModel downloads)
    {
        _session = session;
        _downloads = downloads;
    }

    /// <summary>The saved profiles.</summary>
    public ObservableCollection<ProfileItemViewModel> Profiles { get; } = [];

    /// <summary>True when no profile exists yet.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    /// <summary>Number of managed mods enabled right now; what "Save current" would store.</summary>
    [ObservableProperty]
    public partial int EnabledCount { get; set; }

    /// <summary>Rereads the profiles from disk.</summary>
    public void Reload()
    {
        var manager = _session.Manager;
        Profiles.Clear();
        foreach (var p in manager.Profiles.List())
        {
            var titles = string.Join(", ", p.EnabledMods.Take(6).Select(manager.TitleOf)) + (p.EnabledMods.Length > 6 ? $" and {p.EnabledMods.Length - 6} more" : "");
            Profiles.Add(new ProfileItemViewModel(
                p.Name, p.Description, p.EnabledMods.Length, p.EnabledMods.Count(id => !manager.Library.Contains(id)),
                p.Name == manager.Settings.ActiveProfile, titles));
        }

        IsEmpty = Profiles.Count == 0;
        EnabledCount = manager.EnabledMods().Count;
    }

    /// <summary>Stores the currently enabled mods under a name the user types.</summary>
    [RelayCommand]
    public async Task SaveCurrentAsync()
    {
        var name = await _session.Dialogs.PromptAsync("Save the enabled mods as a profile", "Profile name").ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var manager = _session.Manager;
        if (manager.Profiles.Find(name.Trim()) is not null
            && !await _session.Dialogs.ConfirmAsync("Replace the profile?", $"A profile named “{name.Trim()}” already exists. Its mods will be replaced by the ones enabled now.", "Replace").ConfigureAwait(true))
        {
            return;
        }

        var saved = await _session.RunBackgroundAsync("Saving the profile…", () => manager.SaveCurrentAsProfile(name), null!).ConfigureAwait(true);
        if (saved is not null)
        {
            manager.Settings.ActiveProfile = saved.Name;
            manager.SaveSettings();
            Reload();
            _session.Notify(NotificationKind.Success, $"Saved profile {saved.Name}", $"{saved.EnabledMods.Length} mod(s).");
        }
    }

    /// <summary>Applies a profile after showing what would change.</summary>
    [RelayCommand]
    public async Task ApplyAsync(ProfileItemViewModel? profile)
    {
        if (profile is null)
        {
            return;
        }

        var manager = _session.Manager;
        var preview = await _session.RunBackgroundAsync("Working out the changes…", () => manager.ApplyProfile(profile.Name, dryRun: true), null!).ConfigureAwait(true);
        if (preview is null)
        {
            return;
        }

        if (preview.Count == 0)
        {
            manager.Settings.ActiveProfile = profile.Name;
            manager.SaveSettings();
            Reload();
            _session.Notify(NotificationKind.Info, $"{profile.Name} is already active", "Nothing needs to change.");
            return;
        }

        var enable = preview.Count(o => o.Operation is DeployOp.Deploy or DeployOp.Redeploy);
        var disable = preview.Count(o => o.Operation is DeployOp.Undeploy);
        var blocked = preview.Count(o => o.Operation is DeployOp.Blocked);
        var message = $"This enables {enable} mod(s) and disables {disable}."
                      + (blocked > 0 ? $" {blocked} mod(s) of the profile cannot be enabled because they are not in the library." : "");

        if (!await _session.Dialogs.ConfirmAsync($"Switch to “{profile.Name}”?", message, "Switch").ConfigureAwait(true))
        {
            return;
        }

        var outcomes = await _session.RunBackgroundAsync($"Switching to {profile.Name}…", () => manager.ApplyProfile(profile.Name), null!).ConfigureAwait(true);
        if (outcomes is null)
        {
            return;
        }

        Reload();
        var failed = outcomes.Count(o => !o.Success);
        _session.Notify(
            failed == 0 ? NotificationKind.Success : NotificationKind.Warning,
            $"{profile.Name} is active",
            failed == 0 ? $"{manager.EnabledMods().Count} mod(s) enabled." : $"{failed} mod(s) could not be changed: {outcomes.First(o => !o.Success).Message}");
    }

    /// <summary>Downloads the profile's Workshop mods that are not in the library.</summary>
    [RelayCommand]
    public void InstallMissing(ProfileItemViewModel? profile)
    {
        var stored = profile is null ? null : _session.Manager.Profiles.Find(profile.Name);
        var missing = stored?.EnabledMods.Where(id => !_session.Manager.Library.Contains(id) && !ModManagerService.IsLocalId(id)).ToList();
        if (missing is { Count: > 0 })
        {
            _downloads.Enqueue(missing, $"Mods of {profile!.Name}");
        }
    }

    /// <summary>Deletes a profile after confirmation. The mods are not touched.</summary>
    [RelayCommand]
    public async Task DeleteAsync(ProfileItemViewModel? profile)
    {
        if (profile is not null
            && await _session.Dialogs.ConfirmAsync("Delete this profile?", $"“{profile.Name}” will be deleted. The mods themselves stay installed.", "Delete").ConfigureAwait(true))
        {
            _session.Manager.Profiles.Delete(profile.Name);
            Reload();
        }
    }

    /// <summary>Writes a profile to a file for sharing.</summary>
    [RelayCommand]
    public async Task ExportAsync(ProfileItemViewModel? profile)
    {
        var stored = profile is null ? null : _session.Manager.Profiles.Find(profile.Name);
        if (stored is null)
        {
            return;
        }

        var file = await _session.Picker.PickSaveFileAsync(stored.Name + ".wrmm-profile", ".json").ConfigureAwait(true);
        if (file is not null && await _session.RunBackgroundAsync("Exporting…", () => _session.Manager.Profiles.Export(stored, file)).ConfigureAwait(true))
        {
            _session.Notify(NotificationKind.Success, $"Exported {stored.Name}", file);
        }
    }

    /// <summary>Adds a profile from a file.</summary>
    [RelayCommand]
    public async Task ImportAsync()
    {
        var file = await _session.Picker.PickFileAsync(".json").ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        Profile? imported = null;
        try
        {
            imported = await Task.Run(() => _session.Manager.Profiles.Import(file)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException)
        {
            _session.Notify(NotificationKind.Error, "That file is not a profile", ex.Message);
        }

        if (imported is not null)
        {
            Reload();
            var missing = imported.EnabledMods.Count(id => !_session.Manager.Library.Contains(id));
            _session.Notify(
                NotificationKind.Success, $"Imported profile {imported.Name}",
                missing > 0 ? $"{missing} of its {imported.EnabledMods.Length} mod(s) are not in the library yet. Use “Download missing mods” on the profile." : "");
        }
    }
}

/// <summary>A mod a save needs.</summary>
/// <param name="Id">Workshop id.</param>
/// <param name="Title">Title, or the id when unknown.</param>
/// <param name="Status">"Enabled", "Disabled" or "Missing".</param>
/// <param name="Objects">Names of the mod's objects the save uses.</param>
public sealed record SaveModViewModel(ulong Id, string Title, string Status, string Objects)
{
    /// <summary>True when the mod is installed and enabled.</summary>
    public bool IsReady => Status == "Enabled";
}

/// <summary>One saved game.</summary>
/// <param name="Name">The save's name.</param>
/// <param name="SavedText">When it was last written.</param>
/// <param name="Mods">The mods it needs.</param>
public sealed record SaveItemViewModel(string Name, string SavedText, IReadOnlyList<SaveModViewModel> Mods)
{
    /// <summary>Number of needed mods that are not installed.</summary>
    public int MissingCount => Mods.Count(m => m.Status == "Missing");

    /// <summary>Number of needed mods that are installed but disabled.</summary>
    public int DisabledCount => Mods.Count(m => m.Status == "Disabled");

    /// <summary>True when the save will load with everything it needs.</summary>
    public bool IsReady => MissingCount == 0 && DisabledCount == 0;

    /// <summary>True when something can be done to make the save loadable.</summary>
    public bool CanFix => !IsReady;

    /// <summary>The save's state in a few words.</summary>
    public string StatusText =>
        Mods.Count == 0 ? "Uses no mods"
        : IsReady ? $"Ready – all {Mods.Count} mod(s) enabled"
        : string.Join(", ", new[] { MissingCount > 0 ? $"{MissingCount} missing" : "", DisabledCount > 0 ? $"{DisabledCount} disabled" : "" }.Where(s => s.Length > 0)) + $" of {Mods.Count} mod(s)";

    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"Save {Name}, {StatusText}";
}

/// <summary>The Saves page: which mods each saved game needs.</summary>
public sealed partial class SavesViewModel : ObservableObject
{
    private readonly ManagerSession _session;
    private readonly DownloadsViewModel _downloads;

    /// <summary>Creates the Saves page model.</summary>
    public SavesViewModel(ManagerSession session, DownloadsViewModel downloads)
    {
        _session = session;
        _downloads = downloads;
    }

    /// <summary>The saved games, most recent first.</summary>
    public ObservableCollection<SaveItemViewModel> Saves { get; } = [];

    /// <summary>True when no saved game was found.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    /// <summary>The save whose mods are listed.</summary>
    [ObservableProperty]
    public partial SaveItemViewModel? SelectedSave { get; set; }

    /// <summary>Rebuilds the list from the last scan.</summary>
    public void Reload()
    {
        var manager = _session.Manager;
        var state = manager.State;
        var selected = SelectedSave?.Name;

        Saves.Clear();
        foreach (var save in state.Saves)
        {
            var mods = save.RequiredMods.Select(id =>
            {
                var mod = state.Mods.Where(m => m.Id == id).OrderByDescending(m => m.Enabled).FirstOrDefault();
                var objects = save.References.Where(r => r.ModId == id && r.ObjectName.Length > 0).Select(r => r.ObjectName).Distinct().ToList();
                return new SaveModViewModel(
                    id, manager.TitleOf(id), mod is null ? "Missing" : mod.Enabled ? "Enabled" : "Disabled",
                    string.Join(", ", objects.Take(5)) + (objects.Count > 5 ? $" and {objects.Count - 5} more" : ""));
            }).ToList();

            Saves.Add(new SaveItemViewModel(save.Name, save.SavedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.CurrentCulture), mods));
        }

        IsEmpty = Saves.Count == 0;
        SelectedSave = Saves.FirstOrDefault(s => s.Name == selected) ?? Saves.FirstOrDefault();
    }

    /// <summary>Downloads the save's missing mods and enables everything it needs.</summary>
    [RelayCommand]
    public async Task MakeReadyAsync(SaveItemViewModel? save)
    {
        if (save is null || save.IsReady)
        {
            return;
        }

        var manager = _session.Manager;
        var disabled = save.Mods.Where(m => m.Status == "Disabled" && manager.Library.Contains(m.Id)).Select(m => m.Id).ToList();
        if (disabled.Count > 0)
        {
            await _session.RunBackgroundAsync("Enabling the save's mods…", () => manager.SetEnabled(disabled, true), []).ConfigureAwait(true);
        }

        var missing = save.Mods.Where(m => m.Status == "Missing" && !ModManagerService.IsLocalId(m.Id)).Select(m => m.Id).ToList();
        if (missing.Count > 0)
        {
            _downloads.Enqueue(missing, $"Mods for {save.Name}");
        }
    }
}

/// <summary>One finding of the health check.</summary>
/// <param name="Code">Stable code such as <c>MISSING_DEPENDENCY</c>.</param>
/// <param name="Kind">How serious it is.</param>
/// <param name="Title">One-line summary.</param>
/// <param name="Detail">Full explanation.</param>
/// <param name="Fix">What the user can do about it.</param>
/// <param name="ModIds">The mods concerned.</param>
public sealed record IssueViewModel(string Code, NotificationKind Kind, string Title, string Detail, string Fix, IReadOnlyList<ulong> ModIds)
{
    /// <summary>True when a fix is suggested.</summary>
    public bool HasFix => Fix.Length > 0;

    /// <summary>True when the issue names mods that can be shown in the library.</summary>
    public bool HasMods => ModIds.Count > 0;

    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"{Kind}: {Title}";
}

/// <summary>The Health page: problems found in the installation.</summary>
public sealed partial class HealthViewModel : ObservableObject
{
    private readonly ManagerSession _session;

    /// <summary>Creates the Health page model.</summary>
    public HealthViewModel(ManagerSession session) => _session = session;

    /// <summary>Raised with a library query when the user asks to see an issue's mods.</summary>
    public event EventHandler<string>? ShowInLibraryRequested;

    /// <summary>The findings, most serious first.</summary>
    public ObservableCollection<IssueViewModel> Issues { get; } = [];

    /// <summary>True when nothing was found.</summary>
    [ObservableProperty]
    public partial bool IsHealthy { get; set; } = true;

    /// <summary>"2 errors, 1 warning" or "No problems found".</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>Number of findings that are errors or warnings; shown as a badge.</summary>
    [ObservableProperty]
    public partial int AttentionCount { get; set; }

    /// <summary>Rebuilds the list from the last scan.</summary>
    public void Reload()
    {
        var state = _session.Manager.State;
        Issues.Clear();
        foreach (var issue in state.Issues)
        {
            var kind = issue.Severity switch
            {
                Severity.Error => NotificationKind.Error,
                Severity.Warning => NotificationKind.Warning,
                _ => NotificationKind.Info,
            };
            Issues.Add(new IssueViewModel(issue.Code, kind, issue.Title, issue.Detail, issue.Fix, issue.ModIds));
        }

        var errors = Issues.Count(i => i.Kind == NotificationKind.Error);
        var warnings = Issues.Count(i => i.Kind == NotificationKind.Warning);
        IsHealthy = Issues.Count == 0;
        AttentionCount = errors + warnings;
        Summary = IsHealthy
            ? $"No problems found in {state.Mods.Count} mod(s) and {state.Saves.Count} save(s)."
            : $"{errors} error(s), {warnings} warning(s), {Issues.Count - errors - warnings} note(s).";
    }

    /// <summary>Asks Steam for current versions and requirements, then checks again.</summary>
    [RelayCommand]
    public async Task RecheckAsync()
    {
        var online = await _session.RunAsync(
            "Checking versions and requirements with Steam…",
            () => _session.Manager.RefreshMetadataAsync(TimeSpan.Zero, includeRequirements: true),
            false).ConfigureAwait(true);

        if (!online)
        {
            _session.Notify(NotificationKind.Warning, "Steam could not be reached", "The check used what is known locally, so outdated mods and new requirements may be missed.");
        }
    }

    /// <summary>Shows the mods an issue concerns on the Library page.</summary>
    [RelayCommand]
    public void ShowMods(IssueViewModel? issue)
    {
        if (issue is { HasMods: true })
        {
            ShowInLibraryRequested?.Invoke(this, "id:" + string.Join(',', issue.ModIds));
        }
    }
}
