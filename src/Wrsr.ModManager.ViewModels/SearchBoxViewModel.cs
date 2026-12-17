using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Core.Search;

namespace Wrsr.ModManager.ViewModels;

/// <summary>One entry in the search box's drop-down.</summary>
/// <param name="Text">The complete query to use when the entry is chosen.</param>
/// <param name="Display">Short text shown in the list.</param>
/// <param name="Detail">Secondary text: a count, or what a filter does.</param>
/// <param name="Glyph">Icon glyph that tells the kinds of suggestion apart.</param>
public sealed record SuggestionItem(string Text, string Display, string Detail, string Glyph)
{
    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => Detail.Length > 0 ? $"{Display}, {Detail}" : Display;

    /// <inheritdoc />
    public override string ToString() => Text;
}

/// <summary>A query the user saved under a name.</summary>
/// <param name="Name">The name.</param>
/// <param name="Query">The query text.</param>
public sealed record SavedSearch(string Name, string Query);

/// <summary>
/// The search box in the title bar: the query text, completions while typing, recent searches
/// and saved searches. Pages subscribe to <see cref="Submitted"/>.
/// </summary>
public sealed partial class SearchBoxViewModel : ObservableObject
{
    private readonly ManagerSession _session;

    /// <summary>Creates the search box model.</summary>
    public SearchBoxViewModel(ManagerSession session)
    {
        _session = session;
        ReloadSaved();
    }

    /// <summary>Raised with the query when the user runs a search.</summary>
    public event EventHandler<string>? Submitted;

    /// <summary>Raised with the text on every edit, for search-as-you-type.</summary>
    public event EventHandler<string>? TextEdited;

    /// <summary>Completions for the current text.</summary>
    public ObservableCollection<SuggestionItem> Suggestions { get; } = [];

    /// <summary>Saved searches, by name.</summary>
    public ObservableCollection<SavedSearch> SavedSearches { get; } = [];

    /// <summary>The query as typed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasText))]
    public partial string Text { get; set; } = "";

    /// <summary>Hint shown in the empty box; names the page being searched.</summary>
    [ObservableProperty]
    public partial string Placeholder { get; set; } = "Search mods (Ctrl+K)";

    /// <summary>True when there is something to clear or save.</summary>
    public bool HasText => Text.Trim().Length > 0;

    partial void OnTextChanged(string value)
    {
        UpdateSuggestions();
        TextEdited?.Invoke(this, value);
    }

    /// <summary>Recomputes <see cref="Suggestions"/> for the current text.</summary>
    public void UpdateSuggestions()
    {
        var manager = _session.Manager;
        var suggestions = Suggest.Complete(manager.State.Index, Text, manager.Settings.SearchHistory, 8);
        Suggestions.Clear();
        foreach (var s in suggestions)
        {
            var glyph = s.Kind switch
            {
                SuggestionKind.History => "\uE81C",
                SuggestionKind.Field => "\uE71C",
                SuggestionKind.Value => "\uE8EC",
                SuggestionKind.Title => "\uE8A5",
                _ => "\uE721",
            };
            Suggestions.Add(new SuggestionItem(s.Text, s.Display, s.Detail, glyph));
        }
    }

    /// <summary>Runs the search: remembers the query and tells the current page.</summary>
    [RelayCommand]
    public void Submit()
    {
        _session.Manager.RememberSearch(Text);
        Submitted?.Invoke(this, Text);
    }

    /// <summary>Replaces the text with a suggestion and runs it when it is a complete query.</summary>
    public void Accept(SuggestionItem suggestion)
    {
        Text = suggestion.Text;

        // A field name such as "type:" is only half a query; keep typing instead of searching.
        if (!suggestion.Text.EndsWith(':'))
        {
            Submit();
        }
    }

    /// <summary>Empties the box and shows everything again.</summary>
    [RelayCommand]
    public void Clear()
    {
        Text = "";
        Submitted?.Invoke(this, "");
    }

    /// <summary>Saves the current query under a name the user types.</summary>
    [RelayCommand]
    public async Task SaveCurrentAsync()
    {
        if (!HasText)
        {
            return;
        }

        var name = await _session.Dialogs.PromptAsync("Save this search", "Name", Text.Trim()).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        _session.Manager.Settings.SavedSearches[name.Trim()] = Text.Trim();
        _session.Manager.SaveSettings();
        ReloadSaved();
    }

    /// <summary>Runs a saved search.</summary>
    [RelayCommand]
    public void RunSaved(SavedSearch? saved)
    {
        if (saved is not null)
        {
            Text = saved.Query;
            Submit();
        }
    }

    /// <summary>Deletes a saved search.</summary>
    [RelayCommand]
    public void DeleteSaved(SavedSearch? saved)
    {
        if (saved is not null && _session.Manager.Settings.SavedSearches.Remove(saved.Name))
        {
            _session.Manager.SaveSettings();
            ReloadSaved();
        }
    }

    private void ReloadSaved()
    {
        SavedSearches.Clear();
        foreach (var (name, query) in _session.Manager.Settings.SavedSearches.OrderBy(s => s.Key, StringComparer.OrdinalIgnoreCase))
        {
            SavedSearches.Add(new SavedSearch(name, query));
        }
    }
}
