# Library

The Library lists every mod the game can load, wherever it came from: managed mods, Steam
subscriptions, folders copied in by hand, and loose-file packs. (What those four mean is in
[Getting started](getting-started.md#the-four-kinds-of-mods).)

Everything on this page can be done in the desktop app or with `wrmm`.

## Look through your mods

**App.** Open **Library**. Type in the search box at the top (`Ctrl+K`) to filter as you type, or
tick filters in the panel on the left – each shows how many mods it would leave. Select a mod to
see its picture, description, requirements, the objects it adds, and any warnings.

**Command line.**

```console
$ wrmm list
╭────────────┬───────────────────────┬─────────┬─────────┬──────────┬────────┬────────────╮
│ ID         │ Title                 │ Type    │ Source  │ State    │   Size │ Updated    │
├────────────┼───────────────────────┼─────────┼─────────┼──────────┼────────┼────────────┤
│ 2096038128 │ LK-1 by gachimuchiman │ Vehicle │ Managed │ disabled │ 1.6 MB │ 2020-08-16 │
╰────────────┴───────────────────────┴─────────┴─────────┴──────────┴────────┴────────────╯
1 mod(s).

$ wrmm list type:vehicle is:enabled sort:size     # any search filter works
$ wrmm list --facets                              # also count mods per type, tag, source and state
$ wrmm info 2096038128                            # everything about one mod (id, URL or part of the title)
```

The full filter syntax is in [Search](search.md).

## Switch mods on and off

Only **managed** mods have a switch. Switching never deletes anything: it adds or removes the
mod's link in the game's `workshop_wip` folder.

**App.** Flip the switch on the mod's row. **Enable all shown** and **Disable all shown** in the
toolbar act on the current search result, so `type:vehicle-skin` followed by **Disable all shown**
turns off every vehicle skin.

**Command line.**

```console
$ wrmm enable 2096038128
✓ LK-1 (2096038128): Enabled (linked).

$ wrmm disable "LK-1"          # a title, or part of one, works too
$ wrmm enable --all
$ wrmm disable --all
$ wrmm disable 2096038128 --dry-run     # show what would happen, change nothing
```

When a mod you enable requires other mods that are switched off or missing, the
[health check](troubleshooting.md#health-check-codes) says so (`is:missing-deps` finds them).

Restart the game for changes to take effect.

## Add mods

| You have… | App | Command line |
|---|---|---|
| A Workshop item | **Browse Workshop → Install** | `wrmm install <id or URL>` |
| A Workshop collection | – | `wrmm install <collection id or URL>` |
| A mod folder (contains `workshopconfig.ini`) | **Library → Add → Mod from a folder…** | `wrmm install <folder>` |
| A mod in a `.zip` | **Library → Add → Mod from a .zip file…** | `wrmm install <file.zip>` |
| Loose files for `media_soviet` | **Library → Add → Loose-file pack…** | `wrmm pack install <folder or .zip>` |

Workshop installs are described in [Workshop and downloads](workshop.md).

A folder or `.zip` is copied into the library, so the original can be deleted afterwards. If the
mod has no Workshop id of its own, the manager gives it a local one (starting at 9100000001); such
mods cannot be updated from the Workshop, since they are not on it.

## Update mods

The manager compares each managed mod with the version on the Workshop.

**App.** **Library → Check for updates**. Mods with a newer version get an **Update** button, the
navigation shows how many there are, and `is:outdated` lists them. By default the app also checks
quietly at start-up (turn this off in **Settings**).

**Command line.**

```console
$ wrmm update --check        # report only; exit code 6 when updates exist
Everything is up to date.

$ wrmm update                # download every newer version
$ wrmm update 2096038128     # just one
```

Steam subscriptions are updated by Steam, not by the manager.

## Remove mods

Removing a managed mod deletes it from the library (and from the game, if it was enabled).

- **App:** select the mod and choose **Remove**. You are asked to confirm.
- **Command line:** `wrmm remove <mod>` (add `--yes` to skip the question).

To turn a mod off but keep it, disable it instead. To get rid of a Steam subscription, unsubscribe
in the Steam client.

## Adopt folders that were copied in by hand

If you already installed mods by copying folders into `media_soviet/workshop_wip`, the manager
shows them as **Manual** and does not touch them. **Adopt** moves such a folder into the library
and links it back, so it stays enabled but can now be switched, updated (if its id is a real
Workshop item) and put in profiles.

- **App:** **Adopt** on the mod's row, or **Adopt into library** in its details.
- **Command line:** `wrmm adopt <folder name>` or `wrmm adopt --all`.

## Take over a Steam subscription

A mod subscribed in Steam is always loaded and cannot be switched off from here. If you want it in
profiles, **Copy into library** (`wrmm convert <mod>`) makes a managed copy. Then **unsubscribe in
Steam**: while both exist the game loads the mod twice, and the health check reports it as
`DUPLICATE`.

## Loose-file packs

Some mods are not Workshop items but files that replace parts of the game's `media_soviet` folder –
retextures, music, sound packs. The manager installs these as *packs*:

- every file the pack overwrites is backed up first;
- removing the pack deletes its files and puts the originals back.

```console
$ wrmm pack install "D:\Downloads\Better Roads.zip" --name "Better Roads"
$ wrmm pack list
$ wrmm pack remove "Better Roads"
```

The folder or `.zip` must mirror `media_soviet` (a `media_soviet` folder inside it is found
automatically). Packs are always "on" while installed, and are not part of profiles.

> Verifying the game's files in Steam or GOG Galaxy, or a game update, can overwrite pack files.
> Remove the pack before a game update and install it again afterwards, so the backups stay
> correct.

## Rescan

The manager reads the mod folders when it starts. If you changed something outside it (subscribed
in Steam, copied a folder), choose **Library → Rescan** or press `F5`. `wrmm` always reads the
folders afresh.
