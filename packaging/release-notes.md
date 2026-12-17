## Downloads

| You want | Download |
|---|---|
| The desktop app, installed with a Start menu entry | `WrsrModManager-{{Version}}-win-x64-setup.exe` (or `win-arm64` on Arm PCs) |
| The desktop app without installing | `WrsrModManager-{{Version}}-win-x64.zip` – unzip anywhere and run `WrsrModManager.exe` |
| Only the command-line tool | `wrmm-{{Version}}-win-x64.zip`, `wrmm-{{Version}}-linux-x64.tar.gz` (or the `arm64` builds) |

The desktop app downloads include `wrmm.exe`.

**Windows will warn about an unknown publisher.** The files are not code-signed yet, so SmartScreen
shows "Windows protected your PC" on first run: choose **More info → Run anyway**. To make sure a
download is the file published here, compare its SHA-256 with `SHA256SUMS.txt`
(`Get-FileHash <file>` in PowerShell, `sha256sum -c SHA256SUMS.txt --ignore-missing` on Linux).

Upgrading: run the new installer over the old one, or replace the unzipped folder. Your mods,
profiles and settings live in a separate data folder and are kept.

