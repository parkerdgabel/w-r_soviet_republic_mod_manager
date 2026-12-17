using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Controls;

/// <summary>
/// The three-pane mod list shared by the Library and Browse pages: filters, results, details.
/// </summary>
public sealed partial class ModListView : UserControl
{
    /// <summary>Creates the list for a page's view model.</summary>
    public ModListView(ModListViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    /// <summary>The list being shown.</summary>
    public ModListViewModel ViewModel { get; }

    private static ModItemViewModel? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ModItemViewModel;

    private void OnClearFilters(object sender, RoutedEventArgs e) => _ = ViewModel.ClearFiltersAsync();

    private void OnCorrectionClick(object sender, RoutedEventArgs e) => _ = ViewModel.SearchAsync(ViewModel.CorrectedQuery);

    private void OnFacetClick(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: FacetValueViewModel facet } box)
        {
            facet.IsSelected = box.IsChecked == true;
        }
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortBox.SelectedItem is SortOption option && !Equals(option, ViewModel.SelectedSort))
        {
            ViewModel.SelectedSort = option;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // The list drops its selection while it is being refilled; only a real choice counts.
        if (List.SelectedItem is ModItemViewModel item && !ReferenceEquals(item, ViewModel.SelectedItem))
        {
            ViewModel.SelectedItem = item;
        }
    }

    private async void OnItemToggled(object sender, RoutedEventArgs e)
    {
        // Fires for the user's click and when a recycled row is bound to another mod; only the
        // first differs from what the view model says.
        if (sender is ToggleSwitch toggle && ItemOf(toggle) is { } item && toggle.IsOn != item.IsEnabled)
        {
            item.IsEnabled = toggle.IsOn;
            await ViewModel.SetEnabledAsync(item);
        }
    }

    private void OnInstallClick(object sender, RoutedEventArgs e) => ViewModel.Install(ItemOf(sender));

    private void OnUpdateClick(object sender, RoutedEventArgs e) => ViewModel.Update(ItemOf(sender));

    private async void OnAdoptClick(object sender, RoutedEventArgs e) => await ViewModel.AdoptAsync(ItemOf(sender));

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement anchor || ItemOf(sender) is not { } item)
        {
            return;
        }

        var menu = new MenuFlyout();

        void Add(string text, string glyph, bool available, Action action)
        {
            if (available)
            {
                var entry = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
                entry.Click += (_, _) => action();
                menu.Items.Add(entry);
            }
        }

        Add("Show details", "\uE946", true, () => ViewModel.SelectedItem = item);
        Add("Install", "\uE896", item.CanInstall, () => ViewModel.Install(item));
        Add("Update", "\uE777", item.IsOutdated && item.CanToggle, () => ViewModel.Update(item));
        Add("Open Workshop page", "\uE774", item.WorkshopUrl.Length > 0, () => ViewModel.OpenWorkshopPage(item));
        Add("Adopt into library", "\uE8DE", item.CanAdopt, () => _ = ViewModel.AdoptAsync(item));
        Add("Copy into library", "\uE8C8", item.CanConvert, () => _ = ViewModel.ConvertAsync(item));
        Add("Remove", "\uE74D", item.CanRemove, () => _ = ViewModel.RemoveAsync(item));
        menu.ShowAt(anchor);
    }

    private void OnCloseDetails(object sender, RoutedEventArgs e) => ViewModel.SelectedItem = null;

    private void OnDetailsInstall(object sender, RoutedEventArgs e) => ViewModel.Install(ViewModel.Details.Item);

    private void OnDetailsUpdate(object sender, RoutedEventArgs e) => ViewModel.Update(ViewModel.Details.Item);

    private async void OnDetailsAdopt(object sender, RoutedEventArgs e) => await ViewModel.AdoptAsync(ViewModel.Details.Item);

    private async void OnDetailsConvert(object sender, RoutedEventArgs e) => await ViewModel.ConvertAsync(ViewModel.Details.Item);

    private void OnDetailsOpenPage(object sender, RoutedEventArgs e) => ViewModel.Details.OpenWorkshopPage();

    private void OnDetailsOpenFolder(object sender, RoutedEventArgs e) => ViewModel.Details.OpenFolder();

    private async void OnDetailsRemove(object sender, RoutedEventArgs e) => await ViewModel.RemoveAsync(ViewModel.Details.Item);

    private void OnInstallRequirements(object sender, RoutedEventArgs e) => ViewModel.Details.InstallRequirements();

    private async void OnEnableRequirements(object sender, RoutedEventArgs e) => await ViewModel.Details.EnableRequirementsAsync();
}
