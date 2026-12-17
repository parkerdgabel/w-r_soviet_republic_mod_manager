using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Problems found in the installation.</summary>
public sealed partial class HealthPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public HealthPage(HealthViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The page's view model.</summary>
    public HealthViewModel ViewModel { get; }

    private void OnShowMods(object sender, RoutedEventArgs e) => ViewModel.ShowMods((sender as FrameworkElement)?.DataContext as IssueViewModel);
}
