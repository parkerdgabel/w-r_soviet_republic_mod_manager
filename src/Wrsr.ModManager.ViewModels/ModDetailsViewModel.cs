using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.Services.Workshop;

namespace Wrsr.ModManager.ViewModels;

/// <summary>A required item in the details pane.</summary>
/// <param name="Id">Workshop id.</param>
/// <param name="Title">Title, or the id when unknown.</param>
/// <param name="Status">"Enabled", "Disabled" or "Not installed".</param>
/// <param name="IsSatisfied">True when the item is installed and enabled.</param>
public sealed record RequirementViewModel(ulong Id, string Title, string Status, bool IsSatisfied)
{
    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"Requires {Title}: {Status}";
}

/// <summary>A fact about the mod shown as "label: value" in the details pane.</summary>
/// <param name="Label">What the value is.</param>
/// <param name="Value">The value.</param>
public sealed record DetailFact(string Label, string Value);

/// <summary>The details pane: everything known about the selected mod.</summary>
public sealed partial class ModDetailsViewModel : ObservableObject
{
    private readonly ManagerSession _session;
    private readonly DownloadsViewModel _downloads;
    private int _loadVersion;

    /// <summary>Creates the details pane model.</summary>
    public ModDetailsViewModel(ManagerSession session, DownloadsViewModel downloads)
    {
        _session = session;
        _downloads = downloads;
    }

    /// <summary>Facts such as author, size and folder.</summary>
    public ObservableCollection<DetailFact> Facts { get; } = [];

    /// <summary>Items the mod requires, with their state.</summary>
    public ObservableCollection<RequirementViewModel> Requirements { get; } = [];

    /// <summary>Problems and cautions, most serious first.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Names of the objects (buildings, vehicles, scripts) the mod adds.</summary>
    public ObservableCollection<string> Objects { get; } = [];

    /// <summary>The row the pane describes, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasItem))]
    public partial ModItemViewModel? Item { get; set; }

    /// <summary>The description as formatted runs.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<BBRun> Description { get; set; } = [];

    /// <summary>Names of DLC the mod needs, joined; empty when none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRequiredDlc))]
    public partial string RequiredDlc { get; set; } = "";

    /// <summary>True while Workshop details are being fetched.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>True when a mod is shown.</summary>
    public bool HasItem => Item is not null;

    /// <summary>True when the mod needs DLC.</summary>
    public bool HasRequiredDlc => RequiredDlc.Length > 0;

    /// <summary>True when the mod requires other items.</summary>
    public bool HasRequirements => Requirements.Count > 0;

    /// <summary>True when there is something to warn about.</summary>
    public bool HasWarnings => Warnings.Count > 0;

    /// <summary>True when the mod adds named objects.</summary>
    public bool HasObjects => Objects.Count > 0;

    /// <summary>True when required items are missing and can be downloaded.</summary>
    public bool CanInstallRequirements => Requirements.Any(r => r.Status == "Not installed");

    /// <summary>Shows a mod: what is known locally at once, then Workshop details when they arrive.</summary>
    public async Task LoadAsync(ModItemViewModel? item)
    {
        var version = ++_loadVersion;
        Item = item;
        if (item is null)
        {
            Clear();
            return;
        }

        var manager = _session.Manager;
        var installed = manager.State.Mods.Where(m => m.Id == item.Id).OrderByDescending(m => m.Enabled).FirstOrDefault();
        Fill(item, installed, manager.Catalog.TryGetCached(item.Id));

        if (item.WorkshopUrl.Length == 0)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var fetched = await Task.Run(async () =>
            {
                var details = await manager.Catalog.GetWithRequirementsAsync(item.Id).ConfigureAwait(false);

                // One more request names the required items, so the list shows titles rather than ids.
                if (details is { RequiredItems.Length: > 0 })
                {
                    await manager.Catalog.GetItemsAsync(details.RequiredItems, TimeSpan.FromDays(7)).ConfigureAwait(false);
                }

                return details;
            }).ConfigureAwait(true);
            if (version == _loadVersion && fetched is not null)
            {
                Fill(item, installed, fetched);
            }
        }
        catch (Exception ex) when (ex is WorkshopException or HttpRequestException or IOException)
        {
            // Offline: the cached details stay on screen.
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Downloads the missing required items.</summary>
    [RelayCommand]
    public void InstallRequirements()
    {
        var missing = Requirements.Where(r => r.Status == "Not installed").Select(r => r.Id).ToList();
        if (missing.Count > 0)
        {
            _downloads.Enqueue(missing, $"Requirements of {Item?.Title}");
        }
    }

    /// <summary>Enables the required items that are installed but disabled.</summary>
    [RelayCommand]
    public async Task EnableRequirementsAsync()
    {
        var disabled = Requirements.Where(r => r.Status == "Disabled").Select(r => r.Id).ToList();
        if (disabled.Count > 0)
        {
            await _session.RunBackgroundAsync("Enabling requirements…", () => _session.Manager.SetEnabled(disabled, true), []).ConfigureAwait(true);
        }
    }

    /// <summary>Shows the mod's folder in the file manager.</summary>
    [RelayCommand]
    public void OpenFolder()
    {
        var path = _session.Manager.State.Mods.FirstOrDefault(m => m.Id == Item?.Id)?.Path;
        if (!string.IsNullOrEmpty(path))
        {
            _session.Launcher.OpenFolder(path);
        }
    }

    /// <summary>Opens the mod's Workshop page in the browser.</summary>
    [RelayCommand]
    public void OpenWorkshopPage()
    {
        if (Item is { WorkshopUrl.Length: > 0 })
        {
            _session.Launcher.OpenUrl(Item.WorkshopUrl);
        }
    }

    private void Fill(ModItemViewModel item, InstalledMod? installed, WorkshopItem? workshop)
    {
        var manager = _session.Manager;
        var state = manager.State;

        Facts.Clear();
        void Fact(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                Facts.Add(new DetailFact(label, value));
            }
        }

        Fact("Type", item.CategoryName);
        Fact("Author", workshop?.AuthorName is { Length: > 0 } author ? author : item.Author);
        Fact("Source", item.OriginName);
        Fact("State", item.StateText + (item.IsOutdated ? " – update available" : ""));
        if (workshop is not null)
        {
            Fact("Subscribers", workshop.Subscriptions.ToString("N0", System.Globalization.CultureInfo.CurrentCulture));
            Fact("Updated on Workshop", workshop.UpdatedUtc.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture));
        }

        if (installed is not null)
        {
            Fact("Files", $"{installed.FileCount:N0} files, {Text.FormatSize(installed.SizeBytes)}");
            Fact("Folder", installed.Path);
        }
        else if (workshop is not null)
        {
            Fact("Download size", Text.FormatSize(workshop.FileSizeBytes));
        }

        Fact("Tags", string.Join(", ", (workshop?.Tags ?? []).Concat(installed?.Tags ?? []).Distinct()));
        Fact("Id", item.WorkshopUrl.Length > 0 ? item.Id.ToString() : "");
        var saves = state.Saves.Where(s => s.RequiredMods.Contains(item.Id)).Select(s => s.Name).ToList();
        Fact("Used by saves", string.Join(", ", saves));

        Requirements.Clear();
        foreach (var required in workshop?.RequiredItems ?? [])
        {
            var have = state.Mods.Where(m => m.Id == required).OrderByDescending(m => m.Enabled).FirstOrDefault();
            var status = have is null ? "Not installed" : have.Enabled ? "Enabled" : "Disabled";
            Requirements.Add(new RequirementViewModel(required, manager.TitleOf(required), status, have is { Enabled: true }));
        }

        Objects.Clear();
        foreach (var o in installed?.Objects ?? [])
        {
            Objects.Add(o.Present ? o.Name : o.Name + " (files missing)");
        }

        Warnings.Clear();
        if (installed is { HasPluginDll: true })
        {
            Warnings.Add("Contains DLL code that runs inside the game. Only use plugins from authors you trust.");
        }

        foreach (var problem in installed?.Problems ?? [])
        {
            Warnings.Add(problem.Message);
        }

        RequiredDlc = string.Join(", ", workshop?.RequiredDlc ?? []);
        var description = installed?.Description is { Length: > 0 } local ? local : workshop?.Description ?? "";
        Description = BBCode.ToRuns(description);

        OnPropertyChanged(nameof(HasRequirements));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasObjects));
        OnPropertyChanged(nameof(CanInstallRequirements));
    }

    private void Clear()
    {
        Facts.Clear();
        Requirements.Clear();
        Objects.Clear();
        Warnings.Clear();
        RequiredDlc = "";
        Description = [];
        IsLoading = false;
        OnPropertyChanged(nameof(HasRequirements));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasObjects));
        OnPropertyChanged(nameof(CanInstallRequirements));
    }
}
