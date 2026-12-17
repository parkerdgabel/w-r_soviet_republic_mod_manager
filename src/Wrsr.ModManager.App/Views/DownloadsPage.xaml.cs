using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Running and finished downloads.</summary>
public sealed partial class DownloadsPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public DownloadsPage(DownloadsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The page's view model.</summary>
    public DownloadsViewModel ViewModel { get; }

    private void OnCancelAll(object sender, Microsoft.UI.Xaml.RoutedEventArgs e) => ViewModel.CancelAll();
}
