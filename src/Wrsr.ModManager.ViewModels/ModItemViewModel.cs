using CommunityToolkit.Mvvm.ComponentModel;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Core.Search;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.ViewModels;

/// <summary>One row in a list of mods: an installed mod, a Workshop item, or both.</summary>
public sealed partial class ModItemViewModel : ObservableObject
{
    /// <summary>Creates a row from a search hit.</summary>
    /// <param name="doc">The mod.</param>
    /// <param name="highlightTerms">Search terms to emphasise in the title and snippet.</param>
    public ModItemViewModel(SearchDoc doc, string[] highlightTerms)
    {
        Doc = doc;
        TitleSegments = TextSegment.Split(doc.Title.Length > 0 ? doc.Title : "(untitled)", highlightTerms);
        var snippet = Highlight.Snippet(highlightTerms, doc.Description, 140);
        SnippetSegments = TextSegment.Split(snippet.Text, highlightTerms);
        IsEnabled = doc.Enabled;
    }

    /// <summary>The underlying search document.</summary>
    public SearchDoc Doc { get; }

    /// <summary>The mod's id.</summary>
    public ulong Id => Doc.Id;

    /// <summary>Title, or a placeholder when the mod has none.</summary>
    public string Title => Doc.Title.Length > 0 ? Doc.Title : "(untitled)";

    /// <summary>Title split into plain and highlighted pieces.</summary>
    public IReadOnlyList<TextSegment> TitleSegments { get; }

    /// <summary>A short excerpt of the description around the first match.</summary>
    public IReadOnlyList<TextSegment> SnippetSegments { get; }

    /// <summary>Author name, or empty.</summary>
    public string Author => Doc.Author;

    /// <summary>"by Author", or empty when the author is unknown.</summary>
    public string ByLine => Doc.Author.Length > 0 ? "by " + Doc.Author : "";

    /// <summary>Category shown to users, e.g. "Building skin".</summary>
    public string CategoryName => ModCategoryModule.DisplayName(Doc.Category);

    /// <summary>Segoe Fluent Icons glyph for the category.</summary>
    public string CategoryGlyph => Glyphs.ForCategory(Doc.Category);

    /// <summary>Where the files come from: "Steam subscription", "Managed", …, or "Workshop" when not installed.</summary>
    public string OriginName => Doc.Installed ? SearchDocModule.OriginDisplayName(Doc.Origin) : "Workshop";

    /// <summary>Present on disk.</summary>
    public bool IsInstalled => Doc.Installed;

    /// <summary>True when the mod is not on disk and can be downloaded.</summary>
    public bool CanInstall => !Doc.Installed;

    /// <summary>True when the manager can switch the mod on and off.</summary>
    public bool CanToggle => Doc.Installed && Doc.Origin == ModOrigin.Managed;

    /// <summary>True for folders in <c>workshop_wip</c> that the manager does not own yet.</summary>
    public bool CanAdopt => Doc.Installed && Doc.Origin == ModOrigin.LocalWip;

    /// <summary>True for Steam subscriptions, which can be copied into the library.</summary>
    public bool CanConvert => Doc.Installed && Doc.Origin == ModOrigin.SteamSubscribed;

    /// <summary>True when the manager can delete the mod.</summary>
    public bool CanRemove => Doc.Installed && Doc.Origin is ModOrigin.Managed or ModOrigin.LoosePack;

    /// <summary>True when a newer version exists on the Workshop.</summary>
    public bool IsOutdated => Doc.Outdated;

    /// <summary>True when required items are missing or disabled.</summary>
    public bool HasMissingDependencies => Doc.MissingDependencies;

    /// <summary>True when the scan found problems or the mod ships a plugin DLL.</summary>
    public bool HasWarnings => Doc.HasProblems || Doc.HasPlugin;

    /// <summary>The state in a word or two: "Enabled", "Disabled", "Not installed".</summary>
    public string StateText => !Doc.Installed ? "Not installed" : IsEnabled ? "Enabled" : "Disabled";

    /// <summary>Why the switch is unavailable, for the tooltip; empty when it is available.</summary>
    public string ToggleHint => Doc.Origin switch
    {
        _ when !Doc.Installed => "Install the mod to enable it.",
        ModOrigin.Managed => IsEnabled ? "Enabled: the game loads this mod. Switch off to hide it from the game." : "Disabled: the game does not see this mod. Switch on to enable it.",
        ModOrigin.SteamSubscribed => "Steam loads its subscriptions itself. Unsubscribe in Steam, or convert the mod to a managed one.",
        ModOrigin.LocalWip => "This folder was copied in by hand. Adopt it to switch it on and off.",
        _ => "Loose-file packs are installed or removed as a whole.",
    };

    /// <summary>Size, formatted.</summary>
    public string SizeText => Text.FormatSize(Doc.SizeBytes);

    /// <summary>Last update as a date, or a dash.</summary>
    public string UpdatedText => Doc.UpdatedUtc.Year < 1980 ? "–" : Doc.UpdatedUtc.ToLocalTime().ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Subscriber count for Workshop items, or empty.</summary>
    public string SubscribersText => Doc.Subscriptions > 0 ? Doc.Subscriptions.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " subscribers" : "";

    /// <summary>Path or URL of the preview image, or null when there is none.</summary>
    public string? Preview => Doc.Preview.Length > 0 ? Doc.Preview : null;

    /// <summary>Tag names.</summary>
    public IReadOnlyList<string> Tags => Doc.Tags;

    /// <summary>What a screen reader announces for the row.</summary>
    public string AccessibleName => $"{Title}, {CategoryName}, {StateText}{(IsOutdated ? ", update available" : "")}";

    /// <summary>Whether the game loads the mod. Bound to the row's switch.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(ToggleHint), nameof(AccessibleName))]
    public partial bool IsEnabled { get; set; }

    /// <summary>The page on the Steam Workshop, or empty for mods that are not from the Workshop.</summary>
    public string WorkshopUrl => ModManagerService.IsLocalId(Id) || Doc.Origin == ModOrigin.LoosePack ? "" : GameLauncher.WorkshopPageUrl(Id);
}

/// <summary>Icon glyphs from the Segoe Fluent Icons font.</summary>
public static class Glyphs
{
    /// <summary>The glyph that represents a category.</summary>
    public static string ForCategory(ModCategory category) => category switch
    {
        ModCategory.Building => "\uE80F",
        ModCategory.Vehicle => "\uE804",
        ModCategory.Landscape => "\uE909",
        ModCategory.BuildingSkin => "\uE790",
        ModCategory.VehicleSkin => "\uE771",
        ModCategory.Script => "\uE943",
        ModCategory.Text => "\uE8C1",
        ModCategory.BuildingEditorElement => "\uE74C",
        ModCategory.LoosePack => "\uE8B7",
        _ => "\uE74C",
    };
}
