using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Named sets of enabled mods.</summary>
public sealed partial class ProfilesPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public ProfilesPage(ProfilesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The page's view model.</summary>
    public ProfilesViewModel ViewModel { get; }

    private static ProfileItemViewModel? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ProfileItemViewModel;

    private void OnInstallMissing(object sender, RoutedEventArgs e) => ViewModel.InstallMissing(ItemOf(sender));

    private async void OnApply(object sender, RoutedEventArgs e) => await ViewModel.ApplyAsync(ItemOf(sender));

    private async void OnExport(object sender, RoutedEventArgs e) => await ViewModel.ExportAsync(ItemOf(sender));

    private async void OnDelete(object sender, RoutedEventArgs e) => await ViewModel.DeleteAsync(ItemOf(sender));
}
