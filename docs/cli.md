# `wrmm` – the command-line tool

`wrmm` does everything the desktop app does, on Windows and Linux, and shares its data – use
whichever suits the moment. This page is a guided tour by task. Every command and option is in the
[reference](cli-reference.md), and `wrmm <command> --help` prints the same.

- [Conventions](#conventions)
- [Choose the game](#choose-the-game) – `wrmm game`
- [See what is installed](#see-what-is-installed) – `wrmm list`, `wrmm info`
- [Find mods](#find-mods) – `wrmm search`
- [Install and update](#install-and-update) – `wrmm install`, `wrmm update`
- [Switch mods on and off](#switch-mods-on-and-off) – `wrmm enable`, `wrmm disable`
- [Remove, adopt, convert](#remove-adopt-convert) – `wrmm remove`, `wrmm adopt`, `wrmm convert`
- [Profiles](#profiles) – `wrmm profile`
- [Saves](#saves) – `wrmm save`
- [Loose-file packs](#loose-file-packs) – `wrmm pack`
- [Check for problems](#check-for-problems) – `wrmm doctor`
- [Settings](#settings) – `wrmm config`, `wrmm steamcmd`
- [Scripting](#scripting)

## Conventions

**Naming a mod.** Wherever a command takes a mod you can give its id (`2096038128`), its Workshop
address, or – for installed mods – its title or an unambiguous part of it (`"LK-1"`).

**Options that work everywhere.**

| Option | Effect |
|---|---|
| `--dry-run` | Show what would change; change nothing |
| `--yes`, `-y` | Do not ask for confirmation |
| `--json` | Machine-readable output |
| `--game <folder>` | Use another copy of the game for this one command |
| `--no-color` | No colours (also when the `NO_COLOR` environment variable is set) |
| `--verbose`, `-v` | More detail, including SteamCMD's own output |

Commands that delete something ask first. When output is not a terminal they cannot ask, and stop
with exit code 2 unless you pass `--yes`.

## Choose the game

```console
$ wrmm game detect
$ wrmm game use "D:\GOG Games\Soviet Republic"
$ wrmm game show
Store         GOG
Game folder   D:\GOG Games\Soviet Republic
Manual mods   D:\GOG Games\Soviet Republic\media_soviet\workshop_wip
Saves         D:\GOG Games\Soviet Republic\media_soviet\save (0)
Mod library   C:\Users\you\AppData\Local\WrsrModManager\library
Mods          1 installed, 0 enabled (1 managed, 0 Steam subscriptions, 0 unmanaged, 0 loose packs)
Health        no issues
$ wrmm game launch
```

`wrmm game detect` lists the copies found on Steam, GOG and Epic and selects the first one if none
is selected yet. `wrmm game use` accepts the game folder or any folder inside it, and remembers
it. Most commands pick a detected copy by themselves when none was chosen, and say which.

## See what is installed

```console
$ wrmm list
╭────────────┬───────────────────────┬─────────┬─────────┬──────────┬────────┬────────────╮
│ ID         │ Title                 │ Type    │ Source  │ State    │   Size │ Updated    │
├────────────┼───────────────────────┼─────────┼─────────┼──────────┼────────┼────────────┤
│ 2096038128 │ LK-1 by gachimuchiman │ Vehicle │ Managed │ disabled │ 1.6 MB │ 2020-08-16 │
╰────────────┴───────────────────────┴─────────┴─────────┴──────────┴────────┴────────────╯
1 mod(s).
```

`wrmm list` takes a [search query](user-guide/search.md) to filter and sort:

```console
$ wrmm list is:enabled type:vehicle sort:size
$ wrmm list is:outdated
$ wrmm list --facets          # adds counts per type, tag, source, state and author
```

`wrmm info <mod>` shows one mod in full: state, author, Workshop numbers, files and size, folder,
tags, the objects it adds, what it requires, any problems, and its description.

```console
$ wrmm info 2096038128
── LK-1 ─────────────────────────────────────────────────────────────
Id         2096038128
Type       Vehicle
State      disabled (Managed)
Author     gachimuchiman
Workshop   5,410 subscribers, updated 2020-08-16
Page       https://steamcommunity.com/sharedfiles/filedetails/?id=2096038128
Files      9 files, 1.6 MB
Tags       Vehicle, Trolleybus
Adds       LK1

LK-1 (named after Lazar Kaganovich) is the first Soviet trolleybus. …
```

## Find mods

`wrmm search` searches the Steam Workshop:

```console
$ wrmm search tram depot
$ wrmm search type:building tag:"passenger station" sort:subs
$ wrmm search "škoda" --page 2
$ wrmm search --scope library tram       # installed mods only (same as wrmm list)
$ wrmm search --scope all tram           # both, ranked together
```

Typos are corrected (`Showing results for tatra.`), and a filter name that does not exist is
reported instead of silently ignored. See [Search](user-guide/search.md) for the whole syntax and
[Workshop and downloads](user-guide/workshop.md) for how the Workshop is reached.

## Install and update

```console
$ wrmm install 2096038128                     # a Workshop item, with everything it requires
$ wrmm install <Workshop URL> <another id>    # several at once
$ wrmm install <collection id or URL>         # a whole collection
$ wrmm install "D:\Downloads\my-mod"          # a mod folder
$ wrmm install "D:\Downloads\my-mod.zip"      # a mod in a .zip
```

Installed mods are enabled straight away; `--no-enable` only adds them to the library.
`--no-deps` skips required items, `--force` downloads again. The first Workshop download also
fetches SteamCMD.

```console
$ wrmm update --check        # exit code 6 when updates exist
Everything is up to date.
$ wrmm update                # update everything outdated
$ wrmm update "LK-1"         # or just some
```

## Switch mods on and off

```console
$ wrmm enable 2096038128
✓ LK-1 (2096038128): Enabled (linked).
$ wrmm disable 2096038128
✓ LK-1 (2096038128): Disabled.
$ wrmm enable --all
$ wrmm disable --all
```

Only managed mods can be switched; for Steam subscriptions the command explains why not. Restart
the game afterwards.

## Remove, adopt, convert

```console
$ wrmm remove "LK-1"           # delete a managed mod from the library (asks first)
$ wrmm adopt --all             # take over folders copied into workshop_wip by hand
$ wrmm adopt 1234567890        # or one of them, by folder name
$ wrmm convert 2096038128      # copy a Steam subscription into the library
```

What these mean is explained in [Library](user-guide/library.md).

## Profiles

```console
$ wrmm profile save "Trams only" -d "Just the tram mods"
Saved profile Trams only with 1 mod(s).
$ wrmm profile list
╭───┬────────────┬──────┬────────────┬────────────────────╮
│   │ Name       │ Mods │ Changed    │ Description        │
├───┼────────────┼──────┼────────────┼────────────────────┤
│ ● │ Trams only │    1 │ 2026-12-17 │ Just the tram mods │
╰───┴────────────┴──────┴────────────┴────────────────────╯
$ wrmm profile show "Trams only"
$ wrmm profile apply "Trams only" --dry-run
$ wrmm profile apply "Trams only"
$ wrmm profile export "Trams only" trams.json
$ wrmm profile import trams.json --install
$ wrmm profile delete "Trams only"
```

More in [Profiles](user-guide/profiles.md).

## Saves

```console
$ wrmm save list
$ wrmm save inspect "My Republic"
$ wrmm save inspect "My Republic" --install-missing
```

`wrmm save inspect` lists every mod the save uses and whether it is enabled, disabled or not
installed; it ends with exit code 5 when mods are missing. More in [Saves](user-guide/saves.md).

## Loose-file packs

```console
$ wrmm pack install "D:\Downloads\Better Roads.zip" --name "Better Roads"
$ wrmm pack list
$ wrmm pack remove "Better Roads"
```

More in [Library → Loose-file packs](user-guide/library.md#loose-file-packs).

## Check for problems

```console
$ wrmm doctor
No problems found in 1 mod(s) and 0 save(s).
$ wrmm doctor --online       # ask Steam first, so outdated mods and missing requirements are found
```

Exit code 5 means errors were found. The codes are explained in
[Troubleshooting](user-guide/troubleshooting.md#health-check-codes).

## Settings

```console
$ wrmm config list                       # every setting, its value and what it does
$ wrmm config get deploy-mode
$ wrmm config set deploy-mode copy
$ wrmm config set library-path "E:\WRSR mods"
$ wrmm config set steam-api-key ""       # "" clears a setting
$ wrmm config path                       # where settings, profiles and the library are kept
```

| Setting | Values | Meaning |
|---|---|---|
| `library-path` | a folder; empty = default | Where managed mods are kept |
| `deploy-mode` | `link`, `copy` | How enabled mods reach the game |
| `owner-id-policy` | `keep`, `localsteamuser`, `custom` | `$OWNER_ID` written into enabled mods |
| `custom-owner-id` | a SteamID64 | Used when the policy is `custom` |
| `steam-api-key` | a key; empty = none | Optional; switches Workshop searches to Steam's catalogue API |
| `steamcmd-user` | an account name; empty = anonymous | Account SteamCMD downloads with |
| `check-updates-on-start` | `true`, `false` | Desktop app only |
| `theme` | `system`, `light`, `dark` | Desktop app only |

Disable your mods before moving the library with `library-path`: enabled mods are links into the
old place.

SteamCMD has its own commands:

```console
$ wrmm steamcmd status
$ wrmm steamcmd setup                # download it now rather than at the first install
$ wrmm steamcmd login <account>      # sign in; SteamCMD asks for the password itself
$ wrmm steamcmd login anonymous      # back to anonymous downloads
```

Environment variables:

| Variable | Effect |
|---|---|
| `WRMM_HOME` | Use this folder for all data instead of the default |
| `WRMM_STEAM_API_KEY` | Steam Web API key, taking precedence over the stored one |
| `NO_COLOR` | Plain output |
| `COLUMNS` | Table width when output is redirected |

## Scripting

`--json` prints the result of a command as JSON on standard output and leaves out the messages
meant for people; errors still go to standard error.

```console
$ wrmm list is:outdated --json
$ wrmm search tram type:vehicle --json
$ wrmm profile list --json
```

Exit codes:

| Code | Meaning |
|---|---|
| 0 | Success |
| 1 | The command failed |
| 2 | The command line was not understood, or a confirmation was needed (pass `--yes`) |
| 3 | No game folder is selected and none was found |
| 4 | Some items succeeded and some failed |
| 5 | `doctor` found errors, or `save inspect` found missing mods |
| 6 | `update --check` found newer versions |
| 130 | Cancelled with Ctrl+C |

A nightly update on Windows Task Scheduler or cron is one line:

```console
$ wrmm update --yes
```

And a check that fails a script when a save is not loadable:

```console
$ wrmm save inspect "My Republic" || echo "Install the missing mods first"
```
