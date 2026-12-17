using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Built-in documentation: how the manager works, search syntax, notes per store.</summary>
public sealed partial class HelpPage : UserControl
{
    private const string DocumentationUrl = "https://github.com/parkerdgabel/w-r_soviet_republic_mod_manager/tree/main/docs";
    private readonly ShellViewModel _shell;

    /// <summary>Creates the page.</summary>
    public HelpPage(ShellViewModel shell)
    {
        _shell = shell;
        InitializeComponent();
    }

    /// <summary>The search syntax by example.</summary>
    public IReadOnlyList<SearchExample> Examples => HelpContent.SearchExamples;

    /// <summary>The line that lists the kinds of mods <c>type:</c> accepts.</summary>
    public string TypesLine => $"Types: {HelpContent.CategoryValues}. Several values separated by commas mean any of them. The button next to the search box keeps saved and recent searches.";

    private void OnExampleClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SearchExample example)
        {
            _shell.ShowInLibrary(example.Query);
        }
    }

    private void OnOpenDocs(object sender, RoutedEventArgs e) => _shell.Session.Launcher.OpenUrl(DocumentationUrl);
}
