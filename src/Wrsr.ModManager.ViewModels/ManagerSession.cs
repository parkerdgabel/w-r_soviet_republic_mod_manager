using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.ViewModels;

/// <summary>
/// What every view model shares: the manager, the platform services, the busy indicator and the
/// notification list. Long operations go through <see cref="RunBackgroundAsync{T}"/>, which keeps the
/// interface responsive and turns failures into notifications instead of crashes.
/// </summary>
public sealed partial class ManagerSession : ObservableObject
{
    /// <summary>Creates a session.</summary>
    public ManagerSession(ModManagerService manager, IDispatcher dispatcher, IDialogService dialogs, IFilePicker picker, ILauncher launcher)
    {
        Manager = manager;
        Dispatcher = dispatcher;
        Dialogs = dialogs;
        Picker = picker;
        Launcher = launcher;
    }

    /// <summary>The application service.</summary>
    public ModManagerService Manager { get; }

    /// <summary>Marshals work to the user-interface thread.</summary>
    public IDispatcher Dispatcher { get; }

    /// <summary>Dialogs.</summary>
    public IDialogService Dialogs { get; }

    /// <summary>File and folder pickers.</summary>
    public IFilePicker Picker { get; }

    /// <summary>Opens web pages and folders.</summary>
    public ILauncher Launcher { get; }

    /// <summary>Messages waiting to be read, newest first.</summary>
    public ObservableCollection<Notification> Notifications { get; } = [];

    /// <summary>True while a long operation runs.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>What the running operation is doing, e.g. "Checking for updates…".</summary>
    [ObservableProperty]
    public partial string BusyMessage { get; set; } = "";

    /// <summary>Shows a notification.</summary>
    public void Notify(NotificationKind kind, string title, string message = "") =>
        Dispatcher.Post(() =>
        {
            Notifications.Insert(0, new Notification(kind, title, message));
            while (Notifications.Count > 5)
            {
                Notifications.RemoveAt(Notifications.Count - 1);
            }
        });

    /// <summary>Removes a notification the user has dismissed.</summary>
    public void Dismiss(Notification notification) => Notifications.Remove(notification);

    /// <summary>
    /// Runs <paramref name="work"/> on a background thread while showing <paramref name="message"/>.
    /// Expected failures become an error notification and yield <paramref name="fallback"/>.
    /// </summary>
    public Task<T> RunBackgroundAsync<T>(string message, Func<T> work, T fallback) =>
        RunAsync(message, () => Task.FromResult(work()), fallback);

    /// <summary>
    /// Awaits <paramref name="work"/> while showing <paramref name="message"/>.
    /// Expected failures become an error notification and yield <paramref name="fallback"/>.
    /// </summary>
    public async Task<T> RunAsync<T>(string message, Func<Task<T>> work, T fallback)
    {
        _running++;
        IsBusy = true;
        BusyMessage = message;
        try
        {
            return await Task.Run(work).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is ModManagerException or IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException)
        {
            Notify(NotificationKind.Error, "That did not work", ex.Message);
            return fallback;
        }
        catch (OperationCanceledException)
        {
            return fallback;
        }
        finally
        {
            if (--_running == 0)
            {
                IsBusy = false;
                BusyMessage = "";
            }
        }
    }

    /// <summary>Runs work that returns nothing. Returns true when it completed.</summary>
    public Task<bool> RunBackgroundAsync(string message, Action work) =>
        RunBackgroundAsync(
            message,
            () =>
            {
                work();
                return true;
            },
            false);

    private int _running;
}
