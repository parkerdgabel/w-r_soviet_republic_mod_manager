using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Saved games and the mods they need.</summary>
public sealed partial class SavesPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public SavesPage(SavesViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The page's view model.</summary>
    public SavesViewModel ViewModel { get; }

    private void OnSaveSelected(object sender, SelectionChangedEventArgs e)
    {
        // The list drops its selection while it is being refilled; only a real choice counts.
        if (SaveList.SelectedItem is SaveItemViewModel save && !ReferenceEquals(save, ViewModel.SelectedSave))
        {
            ViewModel.SelectedSave = save;
        }
    }

    private async void OnMakeReady(object sender, RoutedEventArgs e) => await ViewModel.MakeReadyAsync(ViewModel.SelectedSave);
}
