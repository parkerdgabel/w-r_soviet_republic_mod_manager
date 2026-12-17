using System.Diagnostics;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.TestSupport;

namespace Wrsr.ModManager.ViewModels.Tests;

/// <summary>Answers dialogs from a script and records what was asked.</summary>
public sealed class FakeDialogs : IDialogService
{
    public bool ConfirmAnswer { get; set; } = true;

    public Queue<string?> PromptAnswers { get; } = new();

    public List<string> Confirmations { get; } = [];

    public List<string> Prompts { get; } = [];

    public Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        Confirmations.Add($"{title}|{message}|{confirmText}");
        return Task.FromResult(ConfirmAnswer);
    }

    public Task<string?> PromptAsync(string title, string label, string initial = "")
    {
        Prompts.Add(title);
        return Task.FromResult(PromptAnswers.Count > 0 ? PromptAnswers.Dequeue() : null);
    }
}

/// <summary>Returns pre-arranged paths instead of showing pickers.</summary>
public sealed class FakePicker : IFilePicker
{
    public string? Folder { get; set; }

    public string? File { get; set; }

    public string? SaveFile { get; set; }

    public Task<string?> PickFolderAsync() => Task.FromResult(Folder);

    public Task<string?> PickFileAsync(params string[] extensions) => Task.FromResult(File);

    public Task<string?> PickSaveFileAsync(string suggestedName, string extension) => Task.FromResult(SaveFile);
}

/// <summary>Records what would have been opened.</summary>
public sealed class FakeLauncher : ILauncher
{
    public List<string> Urls { get; } = [];

    public List<string> Folders { get; } = [];

    public List<ProcessStartInfo> Consoles { get; } = [];

    public void OpenUrl(string url) => Urls.Add(url);

    public void OpenFolder(string path) => Folders.Add(path);

    public bool RunInConsole(ProcessStartInfo start)
    {
        Consoles.Add(start);
        return true;
    }
}

/// <summary>The whole app minus the views: a shell view model over a throw-away machine and a fake Steam.</summary>
public sealed class ShellHarness : IDisposable
{
    public ShellHarness(bool chooseGame = true)
    {
        GameFolder = Machine.AddStandaloneGame();
        Machine.RegisterGog(GameFolder);

        Steam.Add(100, "Tram Depot", "Building", "Depot").Requires = [200];
        Steam[100].Description = "A [b]depot[/b] for trams.";
        Steam.Add(200, "Shared Textures", "Building");
        Steam.Add(300, "Tatra T3 Tram", "Vehicle", "Tram").ItemType = "WORKSHOP_ITEMTYPE_VEHICLE";
        Steam.Add(310, "Tatra KT4 Tram", "Vehicle", "Tram").ItemType = "WORKSHOP_ITEMTYPE_VEHICLE";

        Manager = Machine.CreateManager();
        Manager.Settings.CheckUpdatesOnStart = false;
        if (chooseGame)
        {
            Manager.UseGame(GameFolder);
        }

        Shell = new ShellViewModel(Manager, new ImmediateDispatcher(), Dialogs, Picker, Launcher);
    }

    public GameFixture Machine { get; } = new();

    public FakeSteam Steam => Machine.Steam;

    public string GameFolder { get; }

    public ModManagerService Manager { get; }

    public FakeDialogs Dialogs { get; } = new();

    public FakePicker Picker { get; } = new();

    public FakeLauncher Launcher { get; } = new();

    public ShellViewModel Shell { get; }

    public string Wip(ulong id) => Path.Combine(GameFolder, "media_soviet", "workshop_wip", id.ToString());

    /// <summary>Installs Workshop items through the real install path and waits for it.</summary>
    public async Task InstallAsync(params ulong[] ids)
    {
        Shell.Downloads.Enqueue(ids, "test");
        await Shell.Downloads.WhenIdleAsync();
    }

    public ModItemViewModel LibraryItem(ulong id) => Shell.Library.Items.Single(i => i.Id == id);

    public IEnumerable<string> Notices => Shell.Session.Notifications.Select(n => $"{n.Kind}: {n.Title} {n.Message}");

    public void Dispose()
    {
        Shell.Dispose();
        Machine.Dispose();
    }
}
