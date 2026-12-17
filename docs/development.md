# Development

## What you need

| To work on | You need |
|---|---|
| Core, Services, ViewModels, CLI, all tests | The [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows, Linux or macOS |
| The desktop app | Windows 10/11 and the .NET 10 SDK. Visual Studio 2026 with the *WinUI application development* workload is convenient but not required |

`global.json` pins the SDK line (10.0.100, rolling forward to newer feature bands).

## Build and test

Everything except the desktop app (any OS):

```console
$ dotnet build WrsrModManager.Portable.slnf
$ eng/test.sh                    # or: eng/test.sh Release
```

Everything, including the desktop app (Windows only):

```console
$ dotnet build WrsrModManager.slnx
$ dotnet run --project src/Wrsr.ModManager.App
```

`WrsrModManager.slnx` is the whole solution; `WrsrModManager.Portable.slnf` is a filter over it
that leaves out the WinUI project, whose XAML compiler only runs on Windows.

### Running tests

The test projects use xUnit v3 on the Microsoft Testing Platform, so each is an executable:

```console
$ dotnet run --project tests/Wrsr.ModManager.Core.Tests
$ dotnet run --project tests/Wrsr.ModManager.Cli.Tests -- -method "*Profiles*"
```

`eng/test.sh` runs all four in turn and fails if any fails. In Git Bash on Windows it works as is.

| Project | Covers |
|---|---|
| `Wrsr.ModManager.Core.Tests` (F#) | Parsers, text folding, search, analysis, deployment planning – example-based and property-based (FsCheck) |
| `Wrsr.ModManager.Services.Tests` | Game discovery, library, links, profiles, packs, Workshop clients against recorded responses, the facade |
| `Wrsr.ModManager.ViewModels.Tests` | The desktop app's behaviour through its view models, with fake dialogs, pickers and launcher |
| `Wrsr.ModManager.Cli.Tests` | `wrmm` commands end to end against a temporary game folder; documentation checks |
| `Wrsr.ModManager.TestSupport` | Shared helpers: builds a fake game folder and a fake Steam |

No test needs the network, Steam, or the game. Tests never touch your real data folder: each
creates its own temporary one.

### Trying things by hand without risk

Point the manager at a scratch data folder and a scratch "game":

```console
$ mkdir -p /tmp/wr/game/media_soviet/workshop_wip && touch /tmp/wr/game/SOVIET64.exe
$ export WRMM_HOME=/tmp/wr/data
$ dotnet run --project src/Wrsr.ModManager.Cli -- game use /tmp/wr/game
$ dotnet run --project src/Wrsr.ModManager.Cli -- search tram
$ dotnet run --project src/Wrsr.ModManager.Cli -- install 2096038128
```

The last two talk to the real Steam Workshop and SteamCMD.

## Packaging

The release files are made by two scripts, the same ones the release workflow runs:

```console
PS> eng/package.ps1 -Version 0.1.0 -Runtime win-x64        # Windows: app zip, wrmm zip, installer
$ eng/package.sh 0.1.0 linux-x64                           # Linux: wrmm tarball
```

Both write to `artifacts/release`. `-Runtime win-arm64` and `linux-arm64` make the Arm builds.
The installer needs [Inno Setup 6](https://jrsoftware.org/isdl.php) (6.3 or newer);
`-SkipInstaller` leaves it out. Its script is `packaging/installer/WrsrModManager.iss`.

The desktop app is unpackaged and self-contained (.NET and the Windows App SDK are inside the
output folder). It is not trimmed: WinUI and trimming do not mix well. `EnableMsixTooling` in
the app project must stay on even though no MSIX is built: it is what puts `WrsrModManager.pri`,
the app's compiled pages, next to the exe, and the app cannot start without it.

Two scripts test the result for real, on Windows:

```console
PS> eng/smoke-app.ps1 -AppDir <folder with the app> -Wrmm <wrmm.exe> -Output artifacts/smoke
PS> eng/test-installer.ps1 -Installer <setup.exe> -Version 0.1.0 -Output artifacts/smoke
```

`smoke-app.ps1` starts the app with a scratch data folder, checks the first-run page, then opens
every page with a stand-in game selected, and saves screenshots. `test-installer.ps1` installs,
checks, starts and uninstalls the installer on the machine it runs on – use it on CI runners and
throwaway machines, not on your own installation.

## Releasing

1. Make sure `main` is green.
2. Start the release, either way:
   - push a tag: `git tag v0.1.0 && git push origin v0.1.0`, or
   - **Actions → Release → Run workflow**, enter the version (`0.1.0`).
3. The **Release** workflow builds, tests and packages on four native runners (Windows and Linux,
   x64 and arm64), adds `SHA256SUMS.txt` and the winget manifests, and creates a **draft**
   release. A version with a suffix (`0.2.0-rc.1`) is marked as a pre-release.
4. Open the draft on the Releases page, read the notes, and press **Publish**. Nothing is public
   before that; to abandon a release, delete the draft.
5. Optionally submit the winget manifests (below).

The version comes from the tag: the workflow passes it to the build, so the app, `wrmm --version`,
the installer and the file names all agree. `<Version>` in `Directory.Build.props` is only the
version of development builds.

A pull request that changes packaging (`eng/`, `packaging/`, the workflow, project files) runs the
same workflow as a rehearsal with version `0.0.<run number>` and publishes nothing.

### winget

Each release carries `winget-manifests-<version>.zip` with manifests for two packages: the desktop
app (from the installer) and `wrmm` (as a portable command from the zip). They are generated by
`eng/winget.ps1` from the templates in `packaging/winget`.

To offer a release through `winget install`, after publishing it:

1. Unzip the manifests. They are already in the folder layout of
   [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs)
   (`manifests/<letter>/<Publisher>/<Package>/<version>/`).
2. Check them locally: `winget validate --manifest <folder>` and, in Windows Sandbox,
   `winget install --manifest <folder>`.
3. Fork `microsoft/winget-pkgs`, add the folders, and open a pull request there. Microsoft's
   validation pipeline installs the package and reviews the manifest.

Before the **first** submission, decide the publisher part of the package identifiers
(`-Publisher` in `eng/winget.ps1`, default `WrsrModManager`). It cannot be renamed afterwards.

### Signing

The Windows files are not code-signed, so SmartScreen warns on first run. If a certificate
becomes available, sign `WrsrModManager.exe`, `wrmm.exe` and the installer in `eng/package.ps1`
(the app and `wrmm` before zipping and before the installer is compiled, the installer after).

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request and on pushes to `main`:

| Job | Runs on | Does |
|---|---|---|
| Portable (Linux) | `ubuntu-latest` | Builds the portable filter, runs all tests, publishes `wrmm` for Linux |
| Desktop app (Windows) | `windows-latest` | Builds the whole solution including the WinUI app, runs all tests, publishes the app and `wrmm` for Windows, then **starts the app** and opens every page (`eng/smoke-app.ps1`) |

Each publishes its output as a build artifact, including the screenshots taken by the smoke test.

`.github/workflows/release.yml` is described under [Releasing](#releasing).

## House rules

- **Warnings are errors**, and public API needs XML documentation (in both languages). Tests and
  the App project are exempt from the documentation rule.
- **Package versions** live in `Directory.Packages.props` (central package management). Project
  files reference packages without versions.
- **Layering.** Core has no I/O and no dependencies beyond FSharp.Core. Services does not know
  about UI. ViewModels does not reference WinUI. If a view needs logic, it goes into a view model
  where a test can reach it.
- **The core's public API must be pleasant from C#:** arrays and records, `[<CompiledName>]` on
  module functions, no `option` or F# `list` in signatures.
- **User-facing text** says what happened and what to do next, in plain words. No internal names,
  no blame.
- **Never modify** Steam's Workshop folder or a `workshop_wip` folder the manager did not create.
- **New behaviour comes with a test.** For CLI output, build the console as `CliHarness` does
  (fixed width, no colour, no CI detection), or the text differs between your machine and CI.

## Keeping the documentation true

- `docs/cli-reference.md` is generated from the command definitions. After changing a command,
  option or description:

  ```console
  $ dotnet run --project src/Wrsr.ModManager.Cli -- docs > docs/cli-reference.md
  ```

  A test fails when the file is out of date.
- `docs/cli.md` must mention every top-level command; a test checks that too.
- The search examples on the app's Help page live in `HelpContent.cs` and are run through the
  real query parser by a test, so an example that stops working fails the build.

## Where to add things

| You want to… | Start in |
|---|---|
| Support a new search filter | `Core/Search/Query.fs` (parse), `Search/Index.fs` (apply), `Search/Suggest.fs`, then `docs/user-guide/search.md` |
| Add a health check | `Core/Analysis.fs`, plus the table in `docs/user-guide/troubleshooting.md` |
| Find the game somewhere new | `Services/Discovery/GameLocator.cs` |
| Add a `wrmm` command | `Cli/Commands/*.cs`, regenerate the reference, mention it in `docs/cli.md` |
| Add a page to the app | A view model in `ViewModels`, an `AppPage` value, a `UserControl` in `App/Views`, and an entry in `ShellView` |
| Add a setting | `Services/Settings/AppSettings.cs`, `wrmm config` in `Cli/Commands/MaintenanceCommands.cs`, `SettingsViewModel`, `SettingsPage.xaml` |

## Known gaps

Good first contributions:

- The app's strings are inline in XAML; they should move to `.resw` resources so the app can be
  translated.
- The app has no icon.
- Health does not yet check that a skin's target object is installed, or that two loose-file packs
  replace the same file.
- The three [unverified game behaviours](mod-format.md#not-verified-against-the-game) need
  someone with the game to confirm.
- Code signing, and with it an MSIX package or a Microsoft Store listing.
- Linux distribution packages (deb, rpm, AUR).
