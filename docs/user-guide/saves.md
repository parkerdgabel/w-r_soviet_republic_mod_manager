# Saves

A saved game records the Workshop mods whose buildings and vehicles it contains. If you load the
save without one of them, the game removes those objects – and if you then save again, they are
gone for good. The manager reads your saves so you can check **before** loading.

It only reads saves. It never changes them.

## See what a save needs

**App.** Open **Saves**. Each save shows when it was written and whether it is ready. Select one
to list its mods, each marked *enabled*, *disabled* or *not installed*, with the objects the save
uses from it.

**Command line.**

```console
$ wrmm save list
$ wrmm save inspect "My Republic"
```

`wrmm save inspect` ends with exit code 5 when mods are missing, which makes it usable in scripts.

## Make a save loadable

- **App:** **Make this save ready** downloads the missing Workshop mods and enables everything the
  save needs.
- **Command line:** `wrmm save inspect "My Republic" --install-missing`.

Nothing else is disabled by this. To get *exactly* the save's mods, make the save ready and then
[save a profile](profiles.md) for it.

The [health check](troubleshooting.md#health-check-codes) also lists every save that needs
missing or disabled mods (`SAVE_MISSING_MODS`, `SAVE_DISABLED_MODS`).

## What the manager can and cannot know

- It finds the mods a save uses by looking for the game's own `workshop_subscribed/<id>/<object>`
  references inside the save's `header.bin`, plus the map named in `script.ini` when the save was
  started on a Workshop map. This does not depend on the save format's version.
- A mod that adds nothing a save can reference – a translation, a script – is not recorded by the
  game and so cannot be listed.
- Mods that were removed from the Workshop cannot be downloaded any more. The save page shows
  their id so you can look for a copy elsewhere.

## Moving a save between Steam and GOG

Saves refer to mods as `workshop_subscribed/<id>`, the way Steam installs them. Whether the game
also resolves those references when the same mod sits in `workshop_wip` – where the manager and
all non-Steam installs put mods – could not be tested without the game.

Before relying on it for an important save: copy the save folder
(`media_soviet/save/<name>`), make the save ready, load it, and check that the modded buildings
and vehicles are there **before** you save over anything. If they are missing, please report it;
see [Troubleshooting](troubleshooting.md#a-save-lost-its-modded-objects).
