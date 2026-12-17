using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.Desktop.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>The mods on this computer.</summary>
public sealed partial class LibraryPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public LibraryPage(LibraryViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ListHost.Content = new ModListView(viewModel);
    }

    /// <summary>The page's view model.</summary>
    public LibraryViewModel ViewModel { get; }
}
