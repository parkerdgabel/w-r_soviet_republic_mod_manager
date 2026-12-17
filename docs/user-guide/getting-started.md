# Getting started

## What you need

- **Workers & Resources: Soviet Republic** from Steam, GOG, Epic, or a plain copy in a folder.
- For the desktop app: Windows 10 version 2004 (build 19041) or newer, or Windows 11, 64-bit.
- For the command-line tool: Windows or Linux, 64-bit.
- An internet connection to browse the Workshop and download mods. Everything else works offline.

You do **not** need the Steam client or a Steam account, unless you want to manage a Steam copy of
the game, or to download one of the few mods that refuse anonymous downloads
([details](workshop.md#mods-that-need-a-steam-account)).

## Install

Get the files from the project's
[Releases page](https://github.com/parkerdgabel/w-r_soviet_republic_mod_manager/releases). Use the
`x64` files on ordinary PCs and the `arm64` files on Arm PCs.

### Desktop app with the installer

Run `WrsrModManager-<version>-win-x64-setup.exe`.

- It installs for your user account only, into `%LOCALAPPDATA%\Programs\WRSR Mod Manager`, and
  does not ask for administrator rights.
- You get a Start menu entry and, if you tick it, a desktop shortcut.
- Tick **Add the wrmm command-line tool to my PATH** if you want to type `wrmm` in any terminal
  (open a new terminal afterwards).

### Desktop app without installing

Unzip `WrsrModManager-<version>-win-x64.zip` anywhere – but not inside the game folder – and run
`WrsrModManager.exe`. Keep the folder together; the exe needs the files next to it. `wrmm.exe`
is in the same folder.

### Command line only

- **Windows:** unzip `wrmm-<version>-win-x64.zip` and put `wrmm.exe` in a folder on your `PATH`.
- **Linux:** `tar -xzf wrmm-<version>-linux-x64.tar.gz`, then move `wrmm` somewhere on your `PATH`
  (for example `~/.local/bin`). It is one self-contained file.

### The Windows warning

The downloads are not code-signed yet. The first time you run the installer or the app, Windows
SmartScreen may show "Windows protected your PC". Choose **More info**, then **Run anyway**.

To be sure a download is the file the project published, compare its SHA-256 with
`SHA256SUMS.txt` from the same release:

```console
PS> Get-FileHash .\WrsrModManager-0.1.0-win-x64-setup.exe      # Windows
$ sha256sum -c SHA256SUMS.txt --ignore-missing                  # Linux
```

### Update

Install the new version over the old one (run the new installer, or replace the unzipped folder).
Your mods, profiles and settings are in the separate [data folder](#where-your-data-is-kept) and
are kept. Close the app first.

### Uninstall

- **Installer:** Windows **Settings → Apps → Installed apps → WRSR Mod Manager → Uninstall**.
- **Zip:** delete the folder.

Either way your [data folder](#where-your-data-is-kept) stays, so your mods and profiles are
still there if you install again. Mods that are enabled in the game keep working, because they
link into that folder. To remove everything, first disable all mods
(`wrmm disable --all`, or switch them off in the Library), then delete the data folder too.

## First run

The manager needs to know which copy of the game to look after.

**Desktop app.** The first screen lists every copy it found – through Steam's library folders,
GOG's and Epic's records, and common install locations. Select one and choose **Use the selected
copy**. If yours is not listed, choose **Choose a folder…** and pick the folder that contains
`SOVIET64.exe` and `media_soviet`.

**Command line.**

```console
$ wrmm game detect
$ wrmm game use "D:\Games\Soviet Republic"      # if it was not found, or to pick another copy
$ wrmm game show
```

You can switch to another copy at any time (**Settings → Game**, or `wrmm game use`). The choice
is remembered; `--game <folder>` uses a different copy for one command only.

Nothing in the game folder is changed by choosing it.

## How enabling and disabling works

The game has no list of enabled mods. At start-up it loads every mod folder it finds in two
places:

| Place | Who puts mods there |
|---|---|
| `<Steam library>/steamapps/workshop/content/784150/<id>/` | The Steam client, for mods you subscribed to |
| `<game>/media_soviet/workshop_wip/<id>/` | You – or this manager |

So a mod is *on* when its folder is in one of those places and *off* when it is not.

The manager keeps the mods it downloads in its own **library** folder, outside the game. Enabling
a mod creates a link to it in `workshop_wip`; disabling removes the link. The mod's files are never
copied or deleted by switching, so it is instant, uses no extra disk space, and cannot damage the
mod. (If links do not suit your setup, the manager can copy instead: see
[Troubleshooting](troubleshooting.md#mods-do-not-appear-in-the-game).)

**Changes take effect the next time the game starts.** Close the game before switching mods or
profiles.

## The four kinds of mods

Where a mod came from decides what the manager may do with it. This is a mod's **Source**: a
column in `wrmm list`, a filter and a line in the details pane in the app, and `origin:` in
searches.

| Source | What it is | What you can do |
|---|---|---|
| **Managed** | Downloaded or imported by the manager; lives in the library | Enable, disable, update, remove, put in profiles |
| **Steam** | Subscribed in the Steam client | View it, open its page. Steam downloads, updates and always loads it; unsubscribe in Steam to turn it off. **Copy into library** (`wrmm convert`) makes a managed copy |
| **Manual** | A folder someone copied into `workshop_wip` by hand | Left untouched until you **Adopt** it (`wrmm adopt`), which moves it into the library and makes it managed |
| **Pack** | Loose files that replace parts of `media_soviet` (textures, music) | Install and remove, with automatic backup of replaced files |

## Where your data is kept

| | Windows | Linux |
|---|---|---|
| Data folder | `%LOCALAPPDATA%\WrsrModManager` | `~/.local/share/wrsr-mod-manager` (or `$XDG_DATA_HOME/wrsr-mod-manager`) |

Inside it: `settings.json`, `profiles/`, `library/` (your managed mods, unless you moved the
library), `cache/` (what is known about Workshop items, for offline search), `packs/` (backups of
files replaced by loose-file packs) and `steamcmd/`.

Set the environment variable `WRMM_HOME` to use a different data folder – useful for keeping
separate setups, and for trying things out safely. The desktop app and `wrmm` share the same data,
so you can mix them freely.

## Next

- [Find and install mods](workshop.md)
- [Manage what you have](library.md)
- [Search like a pro](search.md)
