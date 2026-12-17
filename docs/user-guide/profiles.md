# Profiles

A **profile** is a named list of mods. Applying a profile enables exactly those mods and disables
every other managed mod – one click instead of flipping dozens of switches.

Typical uses:

- one profile per saved game, so each save always gets the mods it was built with;
- a "vanilla" profile with nothing enabled, for testing whether a problem comes from a mod;
- a light profile for a slow computer and a full one for screenshots;
- a shared profile so friends play with the same mods.

Profiles contain **managed mods only**. Steam subscriptions are loaded by Steam regardless, and
loose-file packs are separate.

## Save a profile

Enable the mods you want, then:

- **App:** **Profiles → Save enabled mods as a profile…**, and give it a name.
- **Command line:**

  ```console
  $ wrmm profile save "Trams only" --description "Just the tram mods"
  Saved profile Trams only with 1 mod(s).
  ```

Saving under an existing name replaces that profile.

## Switch to a profile

- **App:** **Switch to this** on the profile. You are shown how many mods will be enabled and
  disabled, and asked to confirm.
- **Command line:**

  ```console
  $ wrmm profile apply "Trams only" --dry-run      # look first
  ✓ LK-1 (2096038128): Would enable 2096038128 (link).

  $ wrmm profile apply "Trams only"
  ```

The profile you last saved or switched to is marked **Active** (`●` in `wrmm profile list`) for
as long as its mods are exactly what is enabled. Flip one switch and no profile is active any
more – save again to update the profile, or switch back to it to undo your changes.

Close the game first; it reads its mod folders only at start-up.

## When a profile's mods are missing

A profile can list mods that are no longer in your library – you removed them, or the profile came
from someone else. The profile shows how many are missing.

- **App:** **Download missing mods** on the profile.
- **Command line:** `wrmm profile show <name>` lists each mod and whether it is present;
  `wrmm install <id>` fetches one.

Applying a profile with missing mods enables the ones you have and tells you which were skipped
(`wrmm` then ends with exit code 4, "some succeeded, some failed").

## Share a profile

- **App:** **Export…** writes the profile to a file; **Import…** reads one.
- **Command line:**

  ```console
  $ wrmm profile export "Trams only" trams.wrmm-profile.json
  $ wrmm profile import trams.wrmm-profile.json --install
  ```

`--install` downloads the profile's Workshop mods that you do not have yet. The file is plain JSON
containing the profile's name, description, dates and the ids of its mods – no personal data. Mods that were imported from a folder or `.zip` have only a local id, which means nothing on
another computer; send those mods along separately.

## Other commands

```console
$ wrmm profile list
$ wrmm profile show "Trams only"
$ wrmm profile delete "Trams only"     # the mods themselves are not touched
```

Profiles are stored as one file each in the `profiles` folder of the
[data folder](getting-started.md#where-your-data-is-kept), so they are easy to back up.
