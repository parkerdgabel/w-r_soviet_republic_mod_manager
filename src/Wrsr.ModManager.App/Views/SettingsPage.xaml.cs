using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Settings.</summary>
public sealed partial class SettingsPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The page's view model.</summary>
    public SettingsViewModel ViewModel { get; }

    private async void OnUseGame(object sender, RoutedEventArgs e) =>
        await ViewModel.UseGameAsync((sender as FrameworkElement)?.DataContext as GameChoiceViewModel);
}
