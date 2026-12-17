using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wrsr.ModManager.Services;
using Wrsr.ModManager.ViewModels;

namespace Wrsr.ModManager.Desktop.Services;

/// <summary>Runs view-model callbacks on the window's thread.</summary>
internal sealed class UiDispatcher(DispatcherQueue queue) : IDispatcher
{
    /// <inheritdoc />
    public void Post(Action action) => queue.TryEnqueue(() => action());
}

/// <summary>Confirmations and one-line prompts as content dialogs.</summary>
internal sealed class DialogService(Func<XamlRoot?> root, Func<ElementTheme> theme) : IDialogService
{
    // Windows shows one content dialog at a time; a second one waits its turn instead of failing.
    private readonly SemaphoreSlim _one = new(1, 1);

    /// <inheritdoc />
    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirmText,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    /// <inheritdoc />
    public async Task<string?> PromptAsync(string title, string label, string initial = "")
    {
        var box = new TextBox { Header = label, Text = initial, MinWidth = 360 };
        box.SelectAll();
        var dialog = new ContentDialog
        {
            Title = title,
            Content = box,
            PrimaryButtonText = "OK",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };

        return await ShowAsync(dialog) == ContentDialogResult.Primary ? box.Text : null;
    }

    private async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        var xamlRoot = root();
        if (xamlRoot is null)
        {
            return ContentDialogResult.None;
        }

        await _one.WaitAsync();
        try
        {
            dialog.XamlRoot = xamlRoot;
            dialog.RequestedTheme = theme();
            if (Application.Current.Resources.TryGetValue("DefaultContentDialogStyle", out var style) && style is Style dialogStyle)
            {
                dialog.Style = dialogStyle;
            }

            return await dialog.ShowAsync();
        }
        finally
        {
            _one.Release();
        }
    }
}

/// <summary>The system's file and folder pickers.</summary>
internal sealed class FilePicker(nint windowHandle) : IFilePicker
{
    /// <inheritdoc />
    public async Task<string?> PickFolderAsync()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    /// <inheritdoc />
    public async Task<string?> PickFileAsync(params string[] extensions)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        foreach (var extension in extensions.Length == 0 ? ["*"] : extensions)
        {
            picker.FileTypeFilter.Add(extension);
        }

        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveFileAsync(string suggestedName, string extension)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = suggestedName };
        picker.FileTypeChoices.Add("File", [extension]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }
}

/// <summary>Opens links, folders and console programs with the shell.</summary>
internal sealed class Launcher : ILauncher
{
    /// <inheritdoc />
    public void OpenUrl(string url) => GameLauncher.TryOpen(url);

    /// <inheritdoc />
    public void OpenFolder(string path)
    {
        if (Directory.Exists(path))
        {
            GameLauncher.TryOpen(path);
        }
    }

    /// <inheritdoc />
    public bool RunInConsole(ProcessStartInfo start)
    {
        try
        {
            // Started through the shell, a console program gets a window of its own.
            start.UseShellExecute = true;
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
