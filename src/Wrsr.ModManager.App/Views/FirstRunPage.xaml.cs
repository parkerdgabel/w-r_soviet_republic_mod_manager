using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Views;

/// <summary>Shown until the user has chosen a copy of the game.</summary>
public sealed partial class FirstRunPage : UserControl
{
    /// <summary>Creates the page.</summary>
    public FirstRunPage(FirstRunViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The page's view model.</summary>
    public FirstRunViewModel ViewModel { get; }

    private void OnGameSelected(object sender, SelectionChangedEventArgs e)
    {
        if (GameList.SelectedItem is GameChoiceViewModel game && !ReferenceEquals(game, ViewModel.SelectedGame))
        {
            ViewModel.SelectedGame = game;
        }
    }

    private void OnContinue(object sender, RoutedEventArgs e) => ViewModel.Continue();
}
