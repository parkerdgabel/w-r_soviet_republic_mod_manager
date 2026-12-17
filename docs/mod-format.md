# How the game stores mods

This is what the manager knows about *Workers & Resources: Soviet Republic* mods, written down for
mod authors, the curious, and anyone working on the manager. It comes from the game's files, the
Steam Workshop, community documentation and the samples used by the automated tests; it was not checked
against the game's source and parts of it are marked as uncertain.

## Where mods live

| Location | Contents |
|---|---|
| `<Steam library>/steamapps/workshop/content/784150/<id>/` | Workshop items the Steam client downloaded for its subscriptions (784150 is the game's Steam app id) |
| `<game>/media_soviet/workshop_wip/<id>/` | "Work in progress" items: where authors build mods before publishing, and where mods are installed by hand |
| `<game>/media_soviet/…` | The game's own data. *Loose-file* mods overwrite files here |
| `<game>/media_soviet/save/<name>/` | Saved games |

The game loads **every** numbered folder in the first two places when it starts. There is no
list of enabled mods anywhere: presence is activation. That is why the manager enables a mod by
putting (a link to) its folder into `workshop_wip` and disables it by taking it out.

`<id>` is the item's Workshop id (`publishedfileid`), a decimal number. The manager gives mods
that never were on the Workshop ids from 9100000001 upwards, far above any id Steam has issued
so far.

## A mod folder

```
2096038128/
├── workshopconfig.ini     what the item is (required)
├── previewimage.png       the picture shown on the Workshop (optional)
├── LK1/                   one folder per object the mod adds
│   ├── script.ini
│   ├── renderconfig.ini
│   ├── model.nmf
│   └── …
└── plugins/               only in mods that carry program code (DLL files)
```

## `workshopconfig.ini`

A text file of `$TOKEN value` lines. An example (the owner id and tag numbers are made up):

```
$ITEM_ID 2096038128
$OWNER_ID 76561198000000000
$ITEM_TYPE WORKSHOP_ITEMTYPE_VEHICLE
$VISIBILITY 2

$ITEM_NAME "LK-1"
$ITEM_DESC "LK-1 (named after Lazar Kaganovich) is the first
Soviet trolleybus."

$TAGS 3 17

$OBJECT_VEHICLE LK1

$END
```

| Token | Meaning |
|---|---|
| `$ITEM_ID` | Workshop id. Should equal the folder name |
| `$OWNER_ID` | SteamID64 of the author's account |
| `$ITEM_TYPE` | Category, see below |
| `$VISIBILITY` | Workshop visibility: 0 private, 1 friends only, 2 public |
| `$ITEM_NAME` | Title, in double quotes |
| `$ITEM_DESC` | Description in double quotes; may span lines and uses Steam's BBCode (`[b]`, `[url=…]`, `[h1]`, `[list]`…) |
| `$TAGS` | Workshop tags as numbers in the game's own numbering. The manager keeps them as they are and takes tag *names* from the Workshop |
| `$OBJECT_BUILDING <folder>` | A building the mod adds; repeatable |
| `$OBJECT_VEHICLE <folder>` | A vehicle; repeatable |
| `$OBJECT_SCRIPT …` | A script; repeatable |
| `$OBJECT_BUILDING_EDITOR_ELEMENT <folder>` | A building-editor element; repeatable |
| `$TARGET_OBJECT_SKIN <object> <material>` | For skins: the object and material being re-skinned; repeatable |
| `$END` | End of file (optional) |

Things seen in real files, all of which the manager's reader accepts:

- UTF-8 with or without a byte-order mark, and Windows-1251 in older Russian mods;
- Windows (CRLF) and Unix (LF) line endings, sometimes mixed;
- tokens in any order, unknown tokens, blank lines, stray whitespace;
- a missing `$END`.

When the manager changes `$OWNER_ID` (an [optional setting](user-guide/troubleshooting.md#mods-do-not-appear-in-the-game))
it rewrites only that line and keeps every other byte, including the encoding and line endings.

## The eight categories

| `$ITEM_TYPE` | Name in the manager | `type:` in searches | Adds |
|---|---|---|---|
| `WORKSHOP_ITEMTYPE_BUILDING` | Building | `building` | Buildings |
| `WORKSHOP_ITEMTYPE_VEHICLE` | Vehicle | `vehicle` | Road vehicles, trains, ships, aircraft |
| `WORKSHOP_ITEMTYPE_LANDSCAPE` | Map | `map` | A map to start a game on |
| `WORKSHOP_ITEMTYPE_BUILDINGSKIN` | Building skin | `building-skin` | Alternative textures for a building |
| `WORKSHOP_ITEMTYPE_VEHICLESKIN` | Vehicle skin | `vehicle-skin` | Alternative liveries for a vehicle |
| `WORKSHOP_ITEMTYPE_SCRIPT` | Script | `script` | Scripted scenarios and tweaks; also the home of DLL plugin mods |
| `WORKSHOP_ITEMTYPE_TEXT` | Text & translation | `text` | Translations and text changes |
| `WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT` | Building editor element | `editor-element` | Parts for the in-game building editor |

On the Workshop, vehicles and buildings carry a second tag for their kind (Bus, Trolleybus, Tram,
Locomotive, Ship, Airplane…; Residential, Factory, Storage, Passenger station…), and items that
need a DLC carry a "Required DLC" entry. Search these with `tag:` and `dlc:`.

**Loose-file packs** are the ninth kind the manager knows, though the game and the Workshop do
not: files meant to be copied over `media_soviet` (road textures, music, sounds). They have no
`workshopconfig.ini`. The manager installs them with a manifest of every file written and a backup
of every file replaced, so they can be removed cleanly.

## DLL plugins

A few mods contain `.dll` files, typically under `plugins/`. These are native code that runs
inside the game with all of your user account's rights, and they generally need a separate mod
loader to be started at all. The manager does not load, inject or execute them. It flags them
(`is:plugin`, `PLUGIN_DLL` in the health check) so that you can decide.

## Saves

```
media_soviet/save/<name>/
├── header.bin     summary and the list of Workshop objects in use
├── script.ini     start settings; names the Workshop map when one was used
└── …              the world itself
```

`header.bin` is binary, but the Workshop objects a save uses appear in it as plain text of the
form `workshop_subscribed/<id>/<object>`. `script.ini` can contain
`$OriginalMapName workshop_subscribed/<id>`. The manager scans for these patterns and nothing
else, so it does not depend on the layout of the rest of the file, which has changed between game
versions.

## Steam's own files

To find the game and your subscriptions the manager reads, and never writes:

| File | Used for |
|---|---|
| `steamapps/libraryfolders.vdf` | The Steam library folders |
| `steamapps/appmanifest_784150.acf` | Where the game is installed |
| `steamapps/workshop/appworkshop_784150.acf` | Subscribed items and the version of each that is on disk |
| `config/loginusers.vdf` | The SteamID of the account last used (for the "use my Steam id" setting) |

GOG copies are found through GOG's registry entry for product 1860281269, Epic copies through the
Epic Games Launcher's manifest files.

## Not verified against the game

These need a real installation to confirm, and each has a setting or a documented workaround:

1. That the game follows directory links (junctions, symlinks) in `workshop_wip`.
   Workaround: [Copy mode](user-guide/troubleshooting.md#mods-do-not-appear-in-the-game).
2. Whether the game ignores `workshop_wip` items whose `$OWNER_ID` is not the current Steam user,
   and what a copy without Steam does. Workaround: the owner-id setting.
3. Whether a save's `workshop_subscribed/<id>` references resolve when the mod is in
   `workshop_wip`. See [Saves](user-guide/saves.md#moving-a-save-between-steam-and-gog).

If you can confirm or refute any of them, an issue with your store and game version is very
welcome.
