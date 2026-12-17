using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wrsr.ModManager.Desktop.Views;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop;

/// <summary>Everything inside the window: title bar with search, navigation, notifications and the pages.</summary>
public sealed partial class ShellView : UserControl
{
    private static readonly TimeSpan NotificationLifetime = TimeSpan.FromSeconds(8);
    private readonly Dictionary<AppPage, UIElement> _pages = [];
    private bool _selecting;

    /// <summary>Creates the shell for a view model.</summary>
    public ShellView(ShellViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        FirstRunHost.Content = new FirstRunPage(viewModel.FirstRun);
        viewModel.PropertyChanged += OnViewModelChanged;
        viewModel.Session.Notifications.CollectionChanged += OnNotificationsChanged;
        Show(viewModel.CurrentPage);
    }

    /// <summary>The root view model.</summary>
    public ShellViewModel ViewModel { get; }

    /// <summary>The element the window uses as its title bar.</summary>
    public UIElement TitleBarElement => AppTitleBar;

    private void Show(AppPage page)
    {
        if (!_pages.TryGetValue(page, out var view))
        {
            view = page switch
            {
                AppPage.Library => new LibraryPage(ViewModel.Library),
                AppPage.Browse => new BrowsePage(ViewModel.Browse),
                AppPage.Downloads => new DownloadsPage(ViewModel.Downloads),
                AppPage.Profiles => new ProfilesPage(ViewModel.Profiles),
                AppPage.Saves => new SavesPage(ViewModel.Saves),
                AppPage.Health => new HealthPage(ViewModel.Health),
                AppPage.Help => new HelpPage(ViewModel),
                _ => new SettingsPage(ViewModel.Settings),
            };
            _pages[page] = view;
        }

        PageHost.Content = view;

        // Keep the navigation pane in step when the view model changed the page itself.
        object? item = page == AppPage.Settings
            ? Nav.SettingsItem
            : Nav.MenuItems.Concat(Nav.FooterMenuItems).OfType<NavigationViewItem>().FirstOrDefault(i => (string)i.Tag == page.ToString());
        if (item is not null && !ReferenceEquals(Nav.SelectedItem, item))
        {
            _selecting = true;
            Nav.SelectedItem = item;
            _selecting = false;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.CurrentPage))
        {
            Show(ViewModel.CurrentPage);
        }
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_selecting)
        {
            return;
        }

        if (args.IsSettingsSelected)
        {
            ViewModel.Navigate(AppPage.Settings);
        }
        else if (args.SelectedItem is NavigationViewItem { Tag: string tag } && Enum.TryParse<AppPage>(tag, out var page))
        {
            ViewModel.Navigate(page);
        }
    }

    private void OnPaneToggleRequested(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;

    private void OnFocusSearch(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        SearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private void OnRescan(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        ViewModel.Library.RefreshCommand.Execute(null);
        args.Handled = true;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // Programmatic changes come from the view model already; only typing goes back to it.
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ViewModel.Search.Text = sender.Text;
        }
    }

    private void OnSearchSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is SuggestionItem suggestion)
        {
            ViewModel.Search.Accept(suggestion);
        }
        else
        {
            ViewModel.Search.Text = sender.Text;
            ViewModel.Search.Submit();
        }
    }

    private void OnSavedSearchesOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout menu)
        {
            return;
        }

        var search = ViewModel.Search;
        menu.Items.Clear();

        var save = new MenuFlyoutItem { Text = "Save the current search…", IsEnabled = search.HasText, Icon = new FontIcon { Glyph = "\uE74E" } };
        save.Click += async (_, _) => await search.SaveCurrentAsync();
        menu.Items.Add(save);

        if (search.SavedSearches.Count > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            var delete = new MenuFlyoutSubItem { Text = "Delete a saved search", Icon = new FontIcon { Glyph = "\uE74D" } };
            foreach (var saved in search.SavedSearches)
            {
                var run = new MenuFlyoutItem { Text = saved.Name, Icon = new FontIcon { Glyph = "\uE734" } };
                ToolTipService.SetToolTip(run, saved.Query);
                run.Click += (_, _) => search.RunSaved(saved);
                menu.Items.Add(run);

                var remove = new MenuFlyoutItem { Text = saved.Name };
                remove.Click += (_, _) => search.DeleteSaved(saved);
                delete.Items.Add(remove);
            }

            menu.Items.Add(delete);
        }

        var history = ViewModel.Session.Manager.Settings.SearchHistory;
        if (history.Count > 0)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            foreach (var query in history.Take(8))
            {
                var recent = new MenuFlyoutItem { Text = query, Icon = new FontIcon { Glyph = "\uE81C" } };
                recent.Click += (_, _) =>
                {
                    search.Text = query;
                    search.Submit();
                };
                menu.Items.Add(recent);
            }
        }
    }

    private void OnLaunchGame(object sender, RoutedEventArgs e) => ViewModel.LaunchGame();

    private void OnNotificationClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (sender.DataContext is Notification notification)
        {
            ViewModel.Session.Dismiss(notification);
        }
    }

    private async void OnNotificationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || e.NewItems is null)
        {
            return;
        }

        // Good news goes away by itself; warnings and errors stay until they are read.
        var passing = e.NewItems.OfType<Notification>().Where(n => n.Kind is NotificationKind.Success or NotificationKind.Info).ToList();
        if (passing.Count == 0)
        {
            return;
        }

        await Task.Delay(NotificationLifetime);
        foreach (var notification in passing)
        {
            ViewModel.Session.Dismiss(notification);
        }
    }
}
