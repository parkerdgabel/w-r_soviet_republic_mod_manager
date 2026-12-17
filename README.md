# WRSR Mod Manager

A mod manager for **Workers & Resources: Soviet Republic** that works the same way whether the
game came from **Steam**, **GOG**, **Epic** or is just a folder on your disk.

- **Browse and install Steam Workshop mods without Steam.** GOG, Epic and standalone players get
  the whole Workshop: search it, install with one click, get updates.
- **Switch mods on and off** without deleting anything, and keep **profiles** – named sets of
  enabled mods – for different saves or play styles.
- **Search that behaves like you expect:** as-you-type results, typo tolerance, filters with live
  counts, sorting, suggestions, saved and recent searches, and Latin letters that find Cyrillic
  titles (`zil` finds `ЗИЛ`).
- **Know before you load a save:** see which mods each saved game needs, and fetch the missing
  ones.
- **Health check:** duplicates, missing requirements, outdated or damaged mods.
- All eight Workshop categories – buildings, vehicles, maps, building skins, vehicle skins,
  scripts, translations, building-editor elements – plus loose-file packs (textures, music) with
  automatic backup and restore.

It comes in two forms that share one engine and one data folder:

| | |
|---|---|
| **Desktop app** (`WrsrModManager.exe`) | Windows 10 (build 19041 or newer) and Windows 11. WinUI 3; follows the Windows light, dark and high-contrast themes; every control is labelled for keyboard and screen-reader use. |
| **Command line** (`wrmm`) | Windows and Linux (including a game running under Proton). Scriptable, `--json` output, `--dry-run`. |

> **Status: first version, not yet proven on a real installation.** The engine and the
> command-line tool are covered by automated tests on Linux and Windows and were exercised against
> the live Steam Workshop. Every build of the desktop app is started for real in CI (first-run
> page, then every page), but nobody has used it by hand yet. How the game reacts to linked mod
> folders and to owner ids could not be checked without the game, so both are settings you can
> change. See
> [what has and has not been tested](docs/user-guide/troubleshooting.md#what-has-and-has-not-been-tested).
> Reports are welcome.

## Get it

Downloads are on the [Releases page](https://github.com/parkerdgabel/w-r_soviet_republic_mod_manager/releases).
Pick one:

| You want | Download | Then |
|---|---|---|
| The desktop app, installed | `WrsrModManager-<version>-win-x64-setup.exe` | Run it. Installs for you only, no administrator rights, with a Start menu entry and an uninstaller |
| The desktop app, portable | `WrsrModManager-<version>-win-x64.zip` | Unzip anywhere (not inside the game folder) and run `WrsrModManager.exe` |
| Only the command line | `wrmm-<version>-win-x64.zip` or `wrmm-<version>-linux-x64.tar.gz` | Unpack and put `wrmm` on your `PATH` |

There are `arm64` builds of each for Arm PCs. Both desktop downloads include `wrmm.exe`, and
nothing else needs to be installed: .NET and the Windows App SDK are inside.

**Windows will warn about an unknown publisher.** The files are not code-signed yet, so on first
run SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**. To check that
a download is the file published here, compare its SHA-256 with `SHA256SUMS.txt` from the same
release (`Get-FileHash <file>` in PowerShell; `sha256sum -c SHA256SUMS.txt --ignore-missing` on
Linux).

Install, update and uninstall are described in
[Getting started](docs/user-guide/getting-started.md#install). To build from source, see
[docs/development.md](docs/development.md).

## Five-minute tour

**Desktop app**

1. Start the app. It finds your copies of the game; pick one (or point it at the folder that
   contains `SOVIET64.exe`).
2. Open **Browse Workshop**, press `Ctrl+K`, type `tram depot` and press Enter.
3. Choose **Install** on a result. The mod and everything it requires are downloaded and enabled.
4. In **Library**, flip a mod's switch to turn it off or on.
5. In **Profiles**, choose **Save enabled mods as a profile…**.
6. Press **Start game**.

**Command line**

```console
$ wrmm game detect                       # find the game (or: wrmm game use "D:\Games\Soviet Republic")
$ wrmm search tram type:vehicle sort:subs
$ wrmm install 2096038128                # by id, Workshop URL, collection, folder or .zip
$ wrmm list
$ wrmm disable 2096038128
$ wrmm profile save "Trams only"
$ wrmm doctor --online
```

## Documentation

| | |
|---|---|
| [Getting started](docs/user-guide/getting-started.md) | Install, first run, how enabling works |
| [Library](docs/user-guide/library.md) | Enable, disable, update, remove, adopt, import, loose-file packs |
| [Search](docs/user-guide/search.md) | Everything the search box understands |
| [Workshop and downloads](docs/user-guide/workshop.md) | Browsing, installing, updates, SteamCMD, API key |
| [Profiles](docs/user-guide/profiles.md) | Named sets of mods, sharing them |
| [Saves](docs/user-guide/saves.md) | What a save needs, making it loadable |
| [Troubleshooting](docs/user-guide/troubleshooting.md) | By symptom and by store; health check codes |
| [Command line guide](docs/cli.md) · [reference](docs/cli-reference.md) | `wrmm` by task, and every command and option |
| [Mod format](docs/mod-format.md) | Folders, `workshopconfig.ini`, categories, saves |
| [Architecture](docs/architecture.md) · [Development](docs/development.md) | How it is built and how to work on it |

## How it works, in one paragraph

The game loads every mod folder it finds in Steam's Workshop folder and in
`media_soviet/workshop_wip` inside the game; there is no list of enabled mods. The manager keeps
the mods it downloads in its own library folder and *links* a mod into `workshop_wip` to enable
it (a directory junction on Windows, which needs no administrator rights), and removes the link
to disable it. Mods are downloaded with Valve's own SteamCMD tool, which the manager fetches on
first use. Mods that the Steam client subscribed to are shown but left to Steam.

## Privacy and safety

- The manager talks only to Steam (`api.steampowered.com`, `steamcommunity.com`, and Valve's
  download servers through SteamCMD). No telemetry, no account.
- It never sees your Steam password. If a download needs a signed-in account, you type the
  password into SteamCMD's own console window.
- It does not inject code into the game. Mods that carry program code (DLL plugins) are flagged so
  you can decide whether you trust them.
- Nothing in the game folder is changed until you enable, adopt or remove a mod, or install a
  loose-file pack; packs back up every file they replace.

## License

[GPL-3.0-or-later](LICENSE), with an [additional permission](LICENSE-EXCEPTION.md) that allows
combining the app with Microsoft's Windows App SDK, which the Windows downloads include. The
bundled components and their licences are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Not affiliated with 3Division, Hooded Horse, Valve, GOG or Epic Games.
*Workers & Resources: Soviet Republic* is a trademark of its owners.
