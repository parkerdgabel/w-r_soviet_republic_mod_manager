using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.Desktop.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>The Steam Workshop catalogue.</summary>
public sealed partial class BrowsePage : UserControl
{
    /// <summary>Creates the page.</summary>
    public BrowsePage(BrowseViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ListHost.Content = new ModListView(viewModel);
    }

    /// <summary>The page's view model.</summary>
    public BrowseViewModel ViewModel { get; }

    private async void OnPrevious(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await ViewModel.PreviousPageAsync();

    private async void OnNext(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => await ViewModel.NextPageAsync();
}
