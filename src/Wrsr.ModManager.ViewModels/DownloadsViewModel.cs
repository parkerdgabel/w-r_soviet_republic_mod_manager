using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wrsr.ModManager.Services;

namespace Wrsr.ModManager.ViewModels;

/// <summary>Where a download job stands.</summary>
public enum DownloadState
{
    /// <summary>Waiting for earlier jobs.</summary>
    Queued,

    /// <summary>Being downloaded.</summary>
    Running,

    /// <summary>Everything in the job succeeded.</summary>
    Done,

    /// <summary>Some items succeeded.</summary>
    Partial,

    /// <summary>Nothing in the job succeeded.</summary>
    Failed,

    /// <summary>Stopped by the user.</summary>
    Cancelled,
}

/// <summary>One download job: one or more Workshop items requested together.</summary>
public sealed partial class DownloadJobViewModel : ObservableObject
{
    /// <summary>Creates a job.</summary>
    public DownloadJobViewModel(string title, IReadOnlyList<ulong> ids, bool isUpdate)
    {
        Title = title;
        Ids = ids;
        IsUpdate = isUpdate;
    }

    /// <summary>What the job is called in the list.</summary>
    public string Title { get; }

    /// <summary>The requested items.</summary>
    public IReadOnlyList<ulong> Ids { get; }

    /// <summary>True for an update of installed mods, false for a new install.</summary>
    public bool IsUpdate { get; }

    /// <summary>Per-item outcomes once the job has finished.</summary>
    public ObservableCollection<InstallResult> Results { get; } = [];

    /// <summary>Where the job stands.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(IsActive), nameof(AccessibleName))]
    public partial DownloadState State { get; set; }

    /// <summary>The latest progress line.</summary>
    [ObservableProperty]
    public partial string Progress { get; set; } = "Waiting…";

    /// <summary>Everything SteamCMD printed for this job.</summary>
    [ObservableProperty]
    public partial string Log { get; set; } = "";

    /// <summary>The state in words.</summary>
    public string StateText => State switch
    {
        DownloadState.Queued => "Queued",
        DownloadState.Running => "Downloading",
        DownloadState.Done => "Done",
        DownloadState.Partial => "Partly done",
        DownloadState.Failed => "Failed",
        _ => "Cancelled",
    };

    /// <summary>True while the job is waiting or running.</summary>
    public bool IsActive => State is DownloadState.Queued or DownloadState.Running;

    /// <summary>What a screen reader announces.</summary>
    public string AccessibleName => $"{Title}: {StateText}";
}

/// <summary>The Downloads page: a queue of Workshop downloads processed one at a time.</summary>
public sealed partial class DownloadsViewModel : ObservableObject
{
    private readonly ManagerSession _session;
    private CancellationTokenSource? _cancellation;
    private Task _worker = Task.CompletedTask;

    /// <summary>Creates the Downloads page model.</summary>
    public DownloadsViewModel(ManagerSession session) => _session = session;

    /// <summary>All jobs of this session, newest first.</summary>
    public ObservableCollection<DownloadJobViewModel> Jobs { get; } = [];

    /// <summary>Number of jobs waiting or running; shown as a badge.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    public partial int ActiveCount { get; set; }

    /// <summary>True while anything is downloading.</summary>
    public bool IsRunning => ActiveCount > 0;

    /// <summary>True when no job has been started yet.</summary>
    public bool IsEmpty => Jobs.Count == 0;

    /// <summary>Completes when the queue is empty. Lets callers (and tests) wait for downloads.</summary>
    public Task WhenIdleAsync() => _worker;

    /// <summary>Queues new items for download; required items are added automatically.</summary>
    public void Enqueue(IReadOnlyList<ulong> ids, string title) => Add(new DownloadJobViewModel(title, ids, isUpdate: false));

    /// <summary>Queues installed mods for an update.</summary>
    public void EnqueueUpdate(IReadOnlyList<ulong> ids, string title) => Add(new DownloadJobViewModel(title, ids, isUpdate: true));

    /// <summary>Stops the running download and clears the queue.</summary>
    [RelayCommand]
    public void CancelAll() => _cancellation?.Cancel();

    /// <summary>Removes finished jobs from the list.</summary>
    [RelayCommand]
    public void ClearFinished()
    {
        foreach (var job in Jobs.Where(j => !j.IsActive).ToList())
        {
            Jobs.Remove(job);
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    private void Add(DownloadJobViewModel job)
    {
        Jobs.Insert(0, job);
        ActiveCount++;
        OnPropertyChanged(nameof(IsEmpty));

        // Jobs run strictly one after another: SteamCMD does not like company.
        var previous = _worker;
        _worker = RunAfterAsync(previous, job);
    }

    private async Task RunAfterAsync(Task previous, DownloadJobViewModel job)
    {
        await previous.ConfigureAwait(true);
        _cancellation ??= new CancellationTokenSource();
        var token = _cancellation.Token;

        try
        {
            if (token.IsCancellationRequested)
            {
                job.State = DownloadState.Cancelled;
                job.Progress = "Cancelled.";
                return;
            }

            job.State = DownloadState.Running;
            var log = new Progress(_session.Dispatcher, line =>
            {
                job.Progress = line;
                job.Log += line + Environment.NewLine;
            });

            var manager = _session.Manager;
            var results = await Task.Run(
                () => job.IsUpdate
                    ? manager.UpdateAsync(job.Ids, log, token)
                    : manager.InstallAsync(job.Ids, enable: manager.Game is not null, log: log, cancellationToken: token),
                token).ConfigureAwait(true);

            foreach (var result in results)
            {
                job.Results.Add(result);
            }

            var failed = results.Count(r => r.Status is InstallStatus.Failed or InstallStatus.NotFound);
            job.State = failed == 0 ? DownloadState.Done : failed == results.Count ? DownloadState.Failed : DownloadState.Partial;
            job.Progress = failed == 0
                ? $"{results.Count} item(s) ready."
                : $"{results.Count - failed} of {results.Count} item(s) ready. " + results.First(r => r.Status is InstallStatus.Failed or InstallStatus.NotFound).Message;
            _session.Notify(
                failed == 0 ? NotificationKind.Success : NotificationKind.Warning,
                failed == 0 ? $"{job.Title}: {(job.IsUpdate ? "updated" : "installed")}" : $"{job.Title}: {failed} item(s) failed",
                failed == 0 ? "" : job.Progress);
        }
        catch (OperationCanceledException)
        {
            job.State = DownloadState.Cancelled;
            job.Progress = "Cancelled.";
        }
        catch (ModManagerException ex)
        {
            job.State = DownloadState.Failed;
            job.Progress = ex.Message;
            _session.Notify(NotificationKind.Error, $"{job.Title}: download failed", ex.Message);
        }
        finally
        {
            ActiveCount--;
            if (ActiveCount == 0)
            {
                _cancellation?.Dispose();
                _cancellation = null;
            }
        }
    }

    private sealed class Progress(IDispatcher dispatcher, Action<string> report) : IProgress<string>
    {
        public void Report(string value) => dispatcher.Post(() => report(value));
    }
}
