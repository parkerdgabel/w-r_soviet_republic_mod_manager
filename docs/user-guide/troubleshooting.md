# Troubleshooting

Start with the **Health** page (or `wrmm doctor --online`). It checks the things that most often go
wrong and says what to do about each. The codes it uses are [listed below](#health-check-codes).

Then find your symptom here.

- [Mods do not appear in the game](#mods-do-not-appear-in-the-game)
- [The game was not found](#the-game-was-not-found)
- [A download failed](#a-download-failed)
- [Linux: SteamCMD could not start](#linux-steamcmd-could-not-start)
- [Workshop search finds nothing or fails](#workshop-search-finds-nothing-or-fails)
- [A save lost its modded objects](#a-save-lost-its-modded-objects)
- [A mod is listed twice / "missing workshop objects"](#a-mod-is-listed-twice)
- [The desktop app does not start or closes](#the-desktop-app-does-not-start-or-closes)
- [Notes for each store](#notes-for-each-store)
- [What has and has not been tested](#what-has-and-has-not-been-tested)

## Mods do not appear in the game

Work down this list; stop when the mod shows up.

1. **Restart the game.** It reads mod folders only when it starts.
2. **Is the mod enabled?** `wrmm list is:enabled`, or the switch in the Library.
3. **Is it the right copy of the game?** `wrmm game show` (or **Settings → Game**) shows which
   folder is managed. If you have two copies, you may be starting the other one.
4. **Does it need a DLC?** Mods marked **Needs paid DLC** are hidden by the game unless you own
   that DLC.
5. **Does it need other mods?** `wrmm list is:missing-deps`.
6. **Switch from Link to Copy.** By default an enabled mod is a *link* in `workshop_wip` that
   points into the manager's library. If the game does not follow links on your system, use real
   copies instead: **Settings → How enabled mods reach the game → Copy**, or

   ```console
   $ wrmm config set deploy-mode copy
   $ wrmm disable --all
   $ wrmm profile apply "<your profile>"      # or enable the mods again
   ```

   Copy mode uses disk space for every enabled mod and makes switching slower, but works on every
   drive. (The manager already falls back to copying by itself when a link cannot be created, for
   example on a FAT or network drive, and says so.)
7. **Change the owner id.** Every mod's `workshopconfig.ini` names the Steam account of its
   author (`$OWNER_ID`). It is not known whether every version of the game accepts mods in
   `workshop_wip` whose owner is somebody else. If the steps above did not help, try
   **Settings → Owner id written into enabled mods → Use my Steam id** (the manager reads the id
   from the Steam installed on this computer), or **Use a custom id** if you have no Steam:

   ```console
   $ wrmm config set owner-id-policy localsteamuser
   $ wrmm config set owner-id-policy custom
   $ wrmm config set custom-owner-id 76561198000000000
   ```

   Then disable and enable the mods so the change is applied. The author's original id is
   remembered, and `wrmm config set owner-id-policy keep` puts it back.
8. **Is the game installed in a folder with non-English characters?** The game is known to have
   trouble listing mods then. The health check reports this as `NON_ASCII_PATH`.

If step 6 or 7 was what fixed it, please open an issue saying which store and game version you
have – that is exactly the information this project is missing.

## The game was not found

Detection looks at Steam's library folders, GOG's and Epic's installation records, and common
folders. A copy that was simply unzipped somewhere cannot be found automatically.

Point the manager at it: **Choose a folder…** on the first screen or in **Settings → Game**, or
`wrmm game use "<folder>"`. The right folder is the one containing `SOVIET64.exe` and
`media_soviet`; any folder inside it works too.

*"That folder cannot be used"* means neither was found there.

Under **Proton** on Linux, the game is found in your Steam library like any other; `wrmm` then
manages it from the Linux side.

## A download failed

The **Downloads** page (or `wrmm install -v`) shows SteamCMD's own messages.

| Message | Meaning and fix |
|---|---|
| *Access denied: this item cannot be downloaded anonymously* | Steam wants a signed-in account for this item. See [Mods that need a Steam account](workshop.md#mods-that-need-a-steam-account). |
| *Signing in to Steam failed* | Wrong account name, or the saved sign-in expired. Run `wrmm steamcmd login <account>` again. |
| The item does not exist | It was removed from the Workshop or made private by its author. |
| Timeouts, or SteamCMD stops while updating itself | Usually a network hiccup at Valve's end. Try again; an interrupted self-update repairs itself on the next run. |
| No connection at all | A firewall or proxy may block SteamCMD, which downloads over its own connections to Valve's content servers, not only HTTPS. |

A failed download never touches the copy you already have: the new version replaces the old one
only after it has arrived completely.

## Linux: SteamCMD could not start

SteamCMD is a 32-bit program. On a 64-bit Linux it needs the 32-bit runtime libraries:

| Distribution | Install |
|---|---|
| Debian, Ubuntu, Mint | `sudo apt install lib32gcc-s1` |
| Fedora | `sudo dnf install glibc.i686 libstdc++.i686` |
| Arch, Manjaro | `sudo pacman -S lib32-gcc-libs` (enable the `multilib` repository first) |

## Workshop search finds nothing or fails

- **"Steam could not be reached"** – you are offline, or Steam is having a bad moment. The
  manager answers from what it has seen before and says so. Library management keeps working.
- **Fewer results than expected** – filters other than `type:`, `tag:` and `sort:` are applied to
  each page of Steam's results, not to the whole Workshop. Page on, or drop a filter. The result
  page tells you how many items the filters hid.
- **No results for anything, for days** – without an API key the manager reads the Workshop's
  public web pages, and a redesign of those pages can break that. Setting a
  [Steam Web API key](workshop.md#the-optional-steam-web-api-key) switches to Steam's official
  catalogue interface. Installing by id (`wrmm install <id>`) does not depend on the web pages.

## A save lost its modded objects

First: **do not save the game.** Quit without saving, so the save on disk stays intact.

1. Open **Saves** (or `wrmm save inspect "<name>"`) and make the save ready.
2. Check for duplicates and disabled requirements in **Health**.
3. Start the game and load again.

If everything the save needs is enabled and objects are still missing, and the save came from a
different store's copy of the game (say, a Steam save on GOG), you may have hit the
[open question about cross-store saves](saves.md#moving-a-save-between-steam-and-gog). Try
**Copy** mode (step 6 above), and please report the result.

## A mod is listed twice

The game is loading the same mod from two places: once as a Steam subscription and once from
`workshop_wip`. The game then complains about missing workshop objects, and saves can break.
Health reports it as `DUPLICATE`. Keep one: either unsubscribe in Steam, or disable (or remove) the
managed copy.

## The desktop app does not start or closes

- It needs **Windows 10 version 2004 (build 19041)** or newer, 64-bit.
- "Windows protected your PC" on first run is SmartScreen reacting to an unsigned download, not a
  crash: choose **More info → Run anyway** ([why](getting-started.md#the-windows-warning)).
- Unzip the whole folder; the `.exe` cannot run on its own.
- If the app hits an unexpected error it shows a message and appends the details to `crash.log` in
  the [data folder](getting-started.md#where-your-data-is-kept). If it cannot even open its
  window, the reason is written to the same file. Attach that file to a bug report
  (it contains folder paths from your computer – look through it first).
- Everything the app does can also be done with `wrmm`, which shares the same data.

## Notes for each store

**Steam.** Mods you subscribed to in Steam appear in the Library as **Steam**; Steam keeps them
updated and the game always loads them. You can use managed mods next to them. Do not have the
same mod both ways.

**GOG.** The game has no Workshop access of its own; the manager provides it. GOG Galaxy's
"Verify / Repair" does not touch `workshop_wip`, but it can overwrite files replaced by
[loose-file packs](library.md#loose-file-packs).

**Epic.** As for GOG. The copy is found through the Epic Games Launcher's installation records.

**Standalone folder.** Choose the folder by hand. Everything else is the same.

**Linux / Proton.** `wrmm` runs natively on Linux and manages a Proton copy through the ordinary
file system. The desktop app is Windows-only.

## Health check codes

`wrmm doctor` and the Health page use these codes. `wrmm doctor` ends with exit code 5 when it
found errors.

| Code | Severity | Meaning | What to do |
|---|---|---|---|
| `DUPLICATE` | Error | A mod is active both as a Steam subscription and in `workshop_wip` | Disable the managed copy or unsubscribe in Steam |
| `MISSING_DEPENDENCY` | Error | A mod requires items that are not installed | Install them (`wrmm install <id>`) |
| `DISABLED_DEPENDENCY` | Warning | A mod requires items that are switched off | Enable them |
| `SAVE_MISSING_MODS` | Warning | A save needs mods that are not installed | [Make the save ready](saves.md#make-a-save-loadable) |
| `SAVE_DISABLED_MODS` | Warning | A save needs mods that are switched off | Enable them, or make the save ready |
| `NON_ASCII_PATH` | Warning | The game folder's path has non-English characters | Move the game to a plain path |
| `OUTDATED` | Info | Newer versions exist on the Workshop | `wrmm update` |
| `PLUGIN_DLL` | Info | A mod contains DLL files, i.e. program code | Keep it only if you trust the author |

Problems with a single mod's folder (`is:problem` finds these mods):

| Code | Severity | Meaning |
|---|---|---|
| `CONFIG_MISSING` | Error | No `workshopconfig.ini`; the game will not recognise the folder as a mod |
| `EMPTY` | Error | The folder contains no files (often an interrupted copy) |
| `TYPE_UNKNOWN` | Warning | The item type is not one the game is known to support |
| `ID_MISMATCH` | Warning | The folder's name and the id inside `workshopconfig.ini` differ |
| `FOLDER_NOT_NUMERIC` | Warning | The folder name is not a number; the game only loads numbered folders |
| `OBJECT_MISSING` | Warning | The mod declares an object whose files are not there |

`OUTDATED` and requirements learned from Steam need a connection: use **Check again with Steam**
or `wrmm doctor --online`.

Not checked (yet): whether a skin's target building or vehicle is installed, and whether two mods
change the same game file.

## What has and has not been tested

So you know how much to trust what:

| | |
|---|---|
| Reading mods, `workshopconfig.ini`, Steam's library files, saves | Automated tests with sample files |
| Search, filters, profiles, enable/disable, packs, adopt | Automated tests on Linux and Windows |
| Workshop search, item details, requirements, update checks | Run against the live Steam Workshop |
| SteamCMD anonymous download of a real mod | Run for real on Linux |
| `wrmm` end to end | Run against a simulated GOG-style game folder |
| The desktop app | Its logic is tested automatically, and every build is started for real on Windows: the first-run page must appear and every page must open. **Nobody has used it by hand yet**, so clicking through real work (installing, profiles, dialogs) is untested in the app itself |
| The installer and the downloads, x64 and Arm | Checked automatically on every release build, on both kinds of Windows machine: the installer installs, the installed app starts and opens every page, and uninstalling removes it and puts `PATH` back exactly. The Linux `wrmm` downloads are unpacked and run. **Nobody has installed it by hand yet** |
| The game loading linked folders; owner-id rules; cross-store saves | **Not tested – needs the game.** Settings exist for each case |
