# winget manifests

Templates for the two packages offered through the Windows Package Manager:

| Package | Installs | From |
|---|---|---|
| `<Publisher>.WrsrModManager` | the desktop app (with `wrmm`) | the per-user installer |
| `<Publisher>.wrmm` | `wrmm` on its own, as a portable command | the `wrmm` zip |

`eng/winget.ps1` fills in the version, the download addresses and the SHA-256 of the release
files, and writes the result in the folder layout of
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs). The release workflow runs it
and attaches the result to each release as `winget-manifests-<version>.zip`.

`<Publisher>` is the first half of the package identifier. It defaults to `WrsrModManager`;
change the default in `eng/winget.ps1` (one place) before the first submission, because an
identifier cannot be renamed once it is in the winget repository.

How to submit them is described in `docs/development.md`.
