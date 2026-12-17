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

## Publish

```console
$ dotnet publish src/Wrsr.ModManager.Cli -c Release -r win-x64   --self-contained -p:PublishSingleFile=true -o artifacts/wrmm-win-x64
$ dotnet publish src/Wrsr.ModManager.Cli -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o artifacts/wrmm-linux-x64
$ dotnet publish src/Wrsr.ModManager.App -c Release -r win-x64 -o artifacts/WrsrModManager-win-x64      # Windows only
```

The desktop app is unpackaged and self-contained (.NET and the Windows App SDK are inside the
output folder). It is not trimmed: WinUI and trimming do not mix well.

## Continuous integration

`.github/workflows/ci.yml` runs on every pull request and on pushes to `main`:

| Job | Runs on | Does |
|---|---|---|
| Portable (Linux) | `ubuntu-latest` | Builds the portable filter, runs all tests, publishes `wrmm` for Linux |
| Desktop app (Windows) | `windows-latest` | Builds the whole solution including the WinUI app, runs all tests, publishes the app and `wrmm` for Windows |

Each publishes its output as a build artifact.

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
- A packaged (MSIX) build and a `winget` manifest.
