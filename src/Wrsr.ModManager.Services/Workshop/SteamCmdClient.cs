using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.RegularExpressions;
using Wrsr.ModManager.Core;
using Wrsr.ModManager.Services.Library;

namespace Wrsr.ModManager.Services.Workshop;

/// <summary>The outcome of downloading one Workshop item.</summary>
/// <param name="Id">The item.</param>
/// <param name="Success">True when the item's files are on disk.</param>
/// <param name="Path">Folder the files were downloaded to (when successful).</param>
/// <param name="Error">Why the download failed (when not successful).</param>
public sealed record SteamCmdItemResult(ulong Id, bool Success, string Path, string Error);

/// <summary>
/// Downloads Workshop items with Valve's SteamCMD, which is how players without the Steam client
/// version of the game get Workshop content. SteamCMD is fetched from Valve on first use and kept
/// in the manager's data folder; nothing is installed system-wide.
/// </summary>
public sealed partial class SteamCmdClient
{
    private const string WindowsUrl = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip";
    private const string LinuxUrl = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd_linux.tar.gz";
    private const string MacUrl = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd_osx.tar.gz";

    /// <summary>Runs a process, reporting each output line; returns the exit code. Replaceable in tests.</summary>
    internal delegate Task<int> ProcessRunner(ProcessStartInfo startInfo, Action<string> onLine, CancellationToken cancellationToken);

    private readonly string _folder;
    private readonly HttpClient _http;
    private readonly ProcessRunner _runner;

    /// <summary>Creates a client that keeps SteamCMD in <paramref name="folder"/>.</summary>
    public SteamCmdClient(string folder, HttpClient http)
        : this(folder, http, RunProcessAsync)
    {
    }

    internal SteamCmdClient(string folder, HttpClient http, ProcessRunner runner)
    {
        _folder = Path.GetFullPath(folder);
        _http = http;
        _runner = runner;
    }

    /// <summary>Full path of the SteamCMD launcher.</summary>
    public string ExecutablePath => Path.Combine(_folder, OperatingSystem.IsWindows() ? "steamcmd.exe" : "steamcmd.sh");

    /// <summary>True when SteamCMD has been downloaded.</summary>
    public bool IsInstalled => File.Exists(ExecutablePath);

    /// <summary>Folder downloaded Workshop items end up in.</summary>
    public string ContentFolder => Path.Combine(_folder, "downloads", "steamapps", "workshop", "content", GameIds.SteamAppId.ToString());

    /// <summary>Downloads and unpacks SteamCMD when it is not there yet.</summary>
    public async Task EnsureInstalledAsync(IProgress<string>? log = null, CancellationToken cancellationToken = default)
    {
        if (IsInstalled)
        {
            return;
        }

        Directory.CreateDirectory(_folder);
        var url = OperatingSystem.IsWindows() ? WindowsUrl : OperatingSystem.IsMacOS() ? MacUrl : LinuxUrl;
        log?.Report($"Downloading SteamCMD from {new Uri(url).Host}…");

        var archive = Path.Combine(_folder, Path.GetFileName(new Uri(url).LocalPath));
        try
        {
            using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(archive);
                await response.Content.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
            }

            if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                FileOps.ExtractZip(archive, _folder);
            }
            else
            {
                await using var compressed = File.OpenRead(archive);
                await using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
                await TarFile.ExtractToDirectoryAsync(gzip, _folder, overwriteFiles: true, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException ex)
        {
            throw new WorkshopException("SteamCMD could not be downloaded. Check your internet connection.", ex);
        }
        finally
        {
            if (File.Exists(archive))
            {
                File.Delete(archive);
            }
        }

        if (!IsInstalled)
        {
            throw new WorkshopException("SteamCMD was downloaded but its launcher is missing from the archive.");
        }

        log?.Report("SteamCMD is ready.");
    }

    /// <summary>
    /// Downloads the given items in one SteamCMD session.
    /// </summary>
    /// <param name="ids">Items to download.</param>
    /// <param name="user">
    /// Steam account name to sign in with, or empty for an anonymous session. A named account must
    /// have signed in once through <see cref="CreateLoginCommand"/> so SteamCMD holds its credentials.
    /// </param>
    /// <param name="log">Receives SteamCMD's output line by line.</param>
    /// <param name="cancellationToken">Cancels the download.</param>
    public async Task<IReadOnlyList<SteamCmdItemResult>> DownloadAsync(
        IReadOnlyList<ulong> ids,
        string user = "",
        IProgress<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        await EnsureInstalledAsync(log, cancellationToken).ConfigureAwait(false);

        var downloads = Path.Combine(_folder, "downloads");
        Directory.CreateDirectory(downloads);

        // Remove leftovers so a stale folder can never be mistaken for a fresh download.
        foreach (var id in ids)
        {
            FileOps.DeleteDirectory(Path.Combine(ContentFolder, id.ToString()));
        }

        var start = new ProcessStartInfo(ExecutablePath) { WorkingDirectory = _folder };
        start.ArgumentList.Add("+force_install_dir");
        start.ArgumentList.Add(downloads);
        start.ArgumentList.Add("+login");
        start.ArgumentList.Add(string.IsNullOrWhiteSpace(user) ? "anonymous" : user.Trim());
        foreach (var id in ids)
        {
            start.ArgumentList.Add("+workshop_download_item");
            start.ArgumentList.Add(GameIds.SteamAppId.ToString());
            start.ArgumentList.Add(id.ToString());
        }

        start.ArgumentList.Add("+quit");

        var lines = new List<string>();
        int exitCode;
        try
        {
            exitCode = await _runner(
                start,
                raw =>
                {
                    // SteamCMD colours its output; the escape codes are noise in a log.
                    var line = AnsiEscape().Replace(raw, "").TrimEnd();
                    if (line.Length == 0)
                    {
                        return;
                    }

                    lock (lines)
                    {
                        lines.Add(line);
                    }

                    log?.Report(line);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            throw new WorkshopException($"SteamCMD could not be started: {ex.Message}", ex);
        }

        var results = ParseOutput(lines, ids, ContentFolder);
        if (results.All(r => !r.Success) && LooksLikeMissingRuntime(exitCode, lines))
        {
            throw new WorkshopException(
                "SteamCMD could not start. It is a 32-bit program and needs the 32-bit runtime libraries: install "
                + "lib32gcc-s1 (Debian, Ubuntu), glibc.i686 and libstdc++.i686 (Fedora) or lib32-gcc-libs (Arch), then try again.");
        }

        return results;
    }

    /// <summary>True when the launcher script could not execute the 32-bit SteamCMD binary.</summary>
    internal static bool LooksLikeMissingRuntime(int exitCode, IEnumerable<string> lines) =>
        !OperatingSystem.IsWindows()
        && (exitCode is 126 or 127
            || lines.Any(l => l.Contains("linux32/steamcmd", StringComparison.Ordinal)
                              && (l.Contains("required file not found", StringComparison.OrdinalIgnoreCase)
                                  || l.Contains("No such file or directory", StringComparison.OrdinalIgnoreCase)
                                  || l.Contains("cannot execute", StringComparison.OrdinalIgnoreCase))));

    /// <summary>
    /// The command that signs an account in interactively. Run it in a visible console window:
    /// SteamCMD asks for the password and Steam Guard code itself and remembers the session, so
    /// the manager never handles the password.
    /// </summary>
    public ProcessStartInfo CreateLoginCommand(string user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        var start = new ProcessStartInfo(ExecutablePath) { WorkingDirectory = _folder, UseShellExecute = false };
        start.ArgumentList.Add("+login");
        start.ArgumentList.Add(user.Trim());
        start.ArgumentList.Add("+quit");
        return start;
    }

    /// <summary>
    /// Works out, per requested item, whether SteamCMD downloaded it. An item counts as downloaded
    /// only when SteamCMD said so and its folder exists with files in it.
    /// </summary>
    internal static IReadOnlyList<SteamCmdItemResult> ParseOutput(IEnumerable<string> lines, IReadOnlyList<ulong> ids, string contentFolder)
    {
        var succeeded = new HashSet<ulong>();
        var errors = new Dictionary<ulong, string>();
        var loginFailure = "";

        foreach (var line in lines)
        {
            var success = SuccessLine().Match(line);
            if (success.Success && ulong.TryParse(success.Groups[1].Value, out var ok))
            {
                succeeded.Add(ok);
                continue;
            }

            var failure = FailureLine().Match(line);
            if (failure.Success && ulong.TryParse(failure.Groups[1].Value, out var failed))
            {
                errors[failed] = failure.Groups[2].Success && failure.Groups[2].Value.Length > 0 ? failure.Groups[2].Value : "Download failed";
                continue;
            }

            var timeout = TimeoutLine().Match(line);
            if (timeout.Success && ulong.TryParse(timeout.Groups[1].Value, out var timedOut))
            {
                errors[timedOut] = "Timed out";
                continue;
            }

            if (line.Contains("FAILED", StringComparison.Ordinal) && line.Contains("login", StringComparison.OrdinalIgnoreCase))
            {
                loginFailure = line.Trim();
            }
        }

        return ids.Select(id =>
        {
            var folder = Path.Combine(contentFolder, id.ToString());
            var hasFiles = Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();

            if (succeeded.Contains(id) && hasFiles)
            {
                return new SteamCmdItemResult(id, true, folder, "");
            }

            var reason = errors.TryGetValue(id, out var error)
                ? Explain(error)
                : loginFailure.Length > 0
                    ? "Signing in to Steam failed: " + loginFailure
                    : succeeded.Contains(id)
                        ? "SteamCMD reported success but no files were found."
                        : "SteamCMD did not report a result for this item.";
            return new SteamCmdItemResult(id, false, "", reason);
        }).ToList();
    }

    private static string Explain(string steamError) => steamError switch
    {
        "Access Denied" => "Access denied: this item cannot be downloaded anonymously. Sign SteamCMD in with a Steam account that owns the game.",
        "File Not Found" => "The item no longer exists on the Workshop.",
        "Failure" => "Steam reported a failure; this is often temporary. Try again.",
        _ => steamError + ".",
    };

    private static async Task<int> RunProcessAsync(ProcessStartInfo startInfo, Action<string> onLine, CancellationToken cancellationToken)
    {
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        startInfo.UseShellExecute = false;
        startInfo.CreateNoWindow = true;

        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onLine(e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                onLine(e.Data);
            }
        };

        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            throw;
        }

        return process.ExitCode;
    }

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex AnsiEscape();

    [GeneratedRegex(@"Success\. Downloaded item (\d+)")]
    private static partial Regex SuccessLine();

    [GeneratedRegex(@"ERROR! Download item (\d+) failed(?: \(([^)]*)\))?")]
    private static partial Regex FailureLine();

    [GeneratedRegex(@"ERROR! Timeout downloading item (\d+)")]
    private static partial Regex TimeoutLine();
}
