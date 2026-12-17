# Architecture

## The shape of it

```
                ┌──────────────────────┐      ┌──────────────────────┐
                │  Wrsr.ModManager.App │      │  Wrsr.ModManager.Cli │
                │  WinUI 3 views (C#)  │      │  wrmm (C#)           │
                └──────────┬───────────┘      └──────────┬───────────┘
                           │                             │
                ┌──────────▼───────────┐                 │
                │ …ModManager.ViewModels│                │
                │ MVVM, no UI types (C#)│                │
                └──────────┬───────────┘                 │
                           │                             │
                ┌──────────▼─────────────────────────────▼───────────┐
                │              Wrsr.ModManager.Services (C#)          │
                │  files, links, registry, HTTP, SteamCMD, settings   │
                └──────────────────────────┬──────────────────────────┘
                                           │
                ┌──────────────────────────▼──────────────────────────┐
                │                Wrsr.ModManager.Core (F#)             │
                │  domain, parsers, search engine, analysis, planning  │
                │  pure: no file system, no network, no clock          │
                └─────────────────────────────────────────────────────┘
```

| Project | Language | Target | Role |
|---|---|---|---|
| `Wrsr.ModManager.Core` | F# | `net10.0` | Everything that can be a pure function |
| `Wrsr.ModManager.Services` | C# | `net10.0` | Everything that touches the outside world |
| `Wrsr.ModManager.ViewModels` | C# | `net10.0` | The desktop app's behaviour, without any UI framework types |
| `Wrsr.ModManager.Cli` | C# | `net10.0` | `wrmm` |
| `Wrsr.ModManager.App` | C# + XAML | `net10.0-windows10.0.26100.0` | WinUI 3 views and the few Windows-specific services |

Dependencies point downwards only. The app and the CLI are two thin shells over the same
`ModManagerService`, which is why they cannot drift apart in behaviour and can share one data
folder.

## Why F# for the core and C# around it

The split follows what each language is good at.

**F# – the rules.** The core is data in, data out: parse this text, rank these documents, given
this state and that goal produce these operations. Discriminated unions and exhaustive matching
make states such as *where a mod came from* or *what a deployment step is* hard to get wrong, and
pure functions are trivial to test – including with generated inputs (FsCheck), which is how the
parsers and the search engine are tested. The core has no I/O, so its tests need no temporary
folders and no mocks.

**C# – the edges.** File systems, the registry, P/Invoke for directory junctions, HTTP, child
processes, and above all XAML: these are where C# has the tooling, the source generators
(CommunityToolkit.Mvvm) and the WinUI support.

**The seam.** The core's public surface is written to look natural from C#: records, arrays and
`null`/empty values rather than F# lists and options, and `[<CompiledName>]` so that
`ModCategory.slug` is `ModCategoryModule.Slug` in C#. No F#-specific types cross the boundary.

## Core (F#)

In compile order:

| File | What it does |
|---|---|
| `Domain.fs` | Mod ids, the categories, origins, store platforms, installed mods, Workshop items, profiles |
| `Text.fs` | Case and accent folding, Cyrillic ↔ Latin transliteration, tokenising, bounded edit distance |
| `WorkshopConfig.fs` | Tolerant reader for `workshopconfig.ini`, and a writer that changes one value and keeps the rest byte for byte |
| `Vdf.fs` | Reader for Valve's KeyValues text files (`libraryfolders.vdf`, `*.acf`, `loginusers.vdf`) |
| `ModScan.fs` | Classifies a mod from its file listing: objects, plugin DLLs, problems |
| `SaveGame.fs` | Finds the Workshop references inside a save |
| `BBCode.fs` | Steam BBCode → a small tree of styled runs (the app renders it, the CLI flattens it) |
| `Search/Query.fs` | The query language: parser, and the editing functions the filter panel uses |
| `Search/Documents.fs` | The searchable view of installed mods and Workshop items |
| `Search/Index.fs` | Inverted index, BM25 ranking with field weights, prefix and typo expansion, filters, facets |
| `Search/Suggest.fs` | Autocomplete |
| `Search/Highlight.fs` | Which parts of a title or description matched |
| `Analysis.fs` | The health checks |
| `Deployment.fs` | Planner: current state + desired set of mods → ordered operations |

### Search

Search is one in-memory engine used for both the Library and Workshop results.

- **Query** – parsed into free-text terms, phrases, exclusions and typed filters. Parsing never
  fails: an unknown field becomes text plus a warning.
- **Index** – one posting list per folded token per field (title, tags, author, description, id).
  Tokens are stored folded and transliterated, so `Škoda`, `skoda` and `Шкода` meet.
- **Matching** – each query term expands to the exact word, words it is a prefix of, and words
  within a small edit distance (stricter for short words), each expansion with a lower weight.
- **Ranking** – BM25 per field, weighted title > tags > author > description, with a boost for
  title matches and a slight one for popularity.
- **Facets** – counted over the result set with each facet's own filter removed, so the counts
  say what you would get by ticking the box.

A library of a few thousand mods indexes in milliseconds, so the index is simply rebuilt whenever
the state changes; there is nothing to keep in sync.

For the Workshop, Steam answers the parts of a query it can (text, required tags, order) and the
engine applies the rest to the returned page; see `Workshop/QueryTranslator.cs`.

### Enabling mods is planning, then doing

`Deployment.fs` takes what is deployed now and what should be, and returns a list of operations
(link, copy, remove, refresh). It decides; it does not act. `DeploymentExecutor` in Services
carries the operations out one at a time and reports each outcome. `--dry-run` and the app's
"this enables 3 mods and disables 2" preview are the plan, printed.

## Services (C#)

| Area | Types | Notes |
|---|---|---|
| Facade | `ModManagerService` | The one entry point the shells use. Holds the current `LibraryState` snapshot; raises `StateChanged` |
| Discovery | `GameLocator`, `IRegistry` | Steam (library files), GOG and Epic (registry and manifests), and plain folders. The registry is behind an interface so the tests run on Linux |
| Library | `LibraryScanner`, `ManagedLibrary`, `DeploymentExecutor`, `DirectoryLink`, `ProfileStore`, `LoosePackInstaller`, `SaveReader` | `DirectoryLink` makes junctions on Windows (no administrator rights needed) and symlinks elsewhere |
| Workshop | `WorkshopCatalog`, `SteamWebApiClient`, `WorkshopPageReader`, `QueryTranslator`, `SteamCmdClient` | The catalogue picks the keyed or keyless route and caches everything it learns |
| Settings | `SettingsStore`, `AppSettings`, `AppPaths` | JSON; the API key is DPAPI-protected on Windows |

**State is a snapshot.** `Refresh()` reads the folders and builds an immutable `LibraryState`
(mods, deployments, saves, issues, search index). Readers take the current snapshot; writers do
their work and refresh. There is no shared mutable model to lock.

**Two ways to the Workshop.** With an API key, `IPublishedFileService/QueryFiles`. Without one,
the public browse pages are read only to learn *which* item ids match; all facts about the items
come from the keyless `GetPublishedFileDetails` API. Requirements and DLC, which that API does not
return, are read from the item's page. Everything lands in one on-disk cache, which is what makes
offline search and titles for not-yet-installed requirements possible.

**Downloads** are delegated to SteamCMD, fetched from Valve on first use. A download lands in
SteamCMD's own folder, is moved to a staging folder in the library, and only then replaces the
previous version.

## ViewModels and App

The app is MVVM with a strict rule: **view models know nothing about WinUI.** They live in a plain
`net10.0` library and talk to the outside through four small interfaces – `IDispatcher`,
`IDialogService`, `IFilePicker`, `ILauncher`. So the behaviour of every page – first run, search
box routing, filters, installing, profiles, saves, health, settings – is exercised by ordinary
unit tests on any OS, with fakes for those four.

`Wrsr.ModManager.App` then contains only what cannot be tested that way: XAML, the code-behind
that forwards events, and the Windows implementations of the four interfaces.

- `ShellView` – title bar with the search box, navigation, notifications, page host.
- `Controls/ModListView` – the list + filter panel + details pane shared by Library and Browse.
- `Views/*` – one `UserControl` per page; each receives its view model in the constructor.
- `Ui.cs` – small static functions used from `x:Bind` (visibility, formatting, rich text).

Compiled bindings (`x:Bind`) are used throughout, so a wrong property name is a build error.

The app is **unpackaged and self-contained**: a folder you unzip, with the .NET runtime and the
Windows App SDK inside. No installer, no Store, no administrator rights.

## Data on disk

```
<data folder>/
├── settings.json          settings, recent and saved searches
├── profiles/<name>.json   one file per profile
├── library/<id>/          managed mods (unless library-path points elsewhere)
├── library/.meta/<id>.json per-mod records: where it came from, its Workshop version, original owner id
├── cache/workshop.json    what is known about Workshop items
├── packs/                 manifests and backups of loose-file packs
├── steamcmd/              SteamCMD
└── crash.log              desktop app only, when something went wrong
```

The settings file is written to a temporary name and renamed into place, so a crash cannot leave
it half-written.

## Decisions worth knowing

- **Links, not a virtual file system.** Tools for other games hook file access so that mods appear
  without touching the game folder. That means injecting code into the game. Here a mod is a
  self-contained folder and the game already loads every folder it finds, so a directory link does
  the job with nothing injected.
- **Steam subscriptions are read-only.** The Steam client owns that folder and would undo any
  change; the manager shows those mods and offers to copy them instead.
- **Foreign folders are left alone.** A folder in `workshop_wip` that the manager did not create
  is never modified until the user adopts it.
- **No key required.** The people who most need this tool – GOG and Epic players – are the ones
  who often cannot get a Steam Web API key.
- **No password handling.** Signing in is done in SteamCMD's own console.
- **Strings are not localised yet.** The app's text is inline in XAML. Moving it to resources is
  mechanical but could not be verified without running the app, so it was left out rather than
  shipped untested.
