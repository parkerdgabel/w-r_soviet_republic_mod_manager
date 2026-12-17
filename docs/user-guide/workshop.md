# Workshop and downloads

The Steam Workshop is where nearly all mods for the game are published. The manager lets every
player use it – including players whose copy of the game is from GOG or Epic and who do not have
Steam installed.

## Find mods

**App.** Open **Browse Workshop**, type in the search box (`Ctrl+K`) and press Enter. With an
empty box you get the most popular items. Use the filter panel for the kind of mod and its tags,
the sort box for the order, and **Previous** / **Next** to page. Select a result to read its
description and see what it requires.

**Command line.**

```console
$ wrmm search tram type:vehicle sort:subs
╭────────────┬─────────────────────────────────────────────┬─────────┬───────────────┬──────────┬────────────╮
│ ID         │ Title                                       │ Type    │ State         │     Size │ Updated    │
├────────────┼─────────────────────────────────────────────┼─────────┼───────────────┼──────────┼────────────┤
│ 2452409213 │ Early soviet trams Kh and KM classes by     │ Vehicle │ not installed │  17.1 MB │ 2021-05-11 │
│            │ ZIMA                                        │         │               │          │            │
│ 1848122646 │ KT8D5-RN2P + Modded T3 by Tigrovica         │ Vehicle │ not installed │  39.6 MB │ 2023-06-20 │
│ …          │                                             │         │               │          │            │

$ wrmm search tram --page 2
$ wrmm info 2452409213
```

All filters are described in [Search](search.md). Results you have already installed are marked.

## Install

**App.** Choose **Install** on a result (or in its details). The **Downloads** page shows the
queue, progress, and a log.

**Command line.** `wrmm install` accepts ids, Workshop addresses and collections, several at once:

```console
$ wrmm install 2096038128
$ wrmm install "https://steamcommunity.com/sharedfiles/filedetails/?id=2096038128"
$ wrmm install 2096038128 1848122646 --no-enable
$ wrmm install <collection id or URL>       # every item in the collection
```

What happens:

1. The manager asks Steam what the item **requires** and adds those items to the download, and
   what they require in turn. (`--no-deps` skips this.)
2. Each item is downloaded with **SteamCMD** into the manager's library.
3. The mods are **enabled** – linked into the game's `workshop_wip` folder. (`--no-enable` leaves
   them off.)

Items that are already in the library and current are skipped (`--force` downloads again). If the
mod is one of your Steam subscriptions, nothing is downloaded: Steam already manages it.

Mods that need a paid DLC are marked **Needs paid DLC** with the DLC's name. They download fine,
but the game only shows them if you own that DLC.

## SteamCMD

SteamCMD is Valve's own command-line download tool. It is the only reliable way to get Workshop
files without the Steam client.

- The manager downloads SteamCMD from Valve the first time it is needed (it grows to a few hundred
  megabytes once it has updated itself) and keeps it in the [data folder](getting-started.md#where-your-data-is-kept). You
  can do it up front: **Settings → SteamCMD → Download now**, or `wrmm steamcmd setup`.
- Downloads are **anonymous** by default: no Steam account is involved.
- `wrmm steamcmd status` shows whether it is installed and which account it uses.
- On Linux, SteamCMD is a 32-bit program and needs 32-bit runtime libraries; see
  [Troubleshooting](troubleshooting.md#linux-steamcmd-could-not-start).

### Mods that need a Steam account

Anonymous downloads work for this game's Workshop in general, but Steam can refuse them for
particular items. The download then fails with *Access denied: this item cannot be downloaded
anonymously*. To download such an item you need a Steam account **that owns the game**:

1. **App:** **Settings → Steam account for downloads**, type the account name, choose **Sign in…**.
   **Command line:** `wrmm steamcmd login <account name>`.
2. A SteamCMD console window opens and asks for the password and Steam Guard code. You type them
   into SteamCMD itself; the manager never sees or stores them. SteamCMD remembers the sign-in.
3. Install the mod again.

`wrmm steamcmd login anonymous` (or clearing the account name in Settings) goes back to anonymous
downloads.

If you own the game only on GOG or Epic, you have no such account, and those few items cannot be
downloaded by any tool. Ask the author for a direct download and add it with
[**Add → Mod from a .zip file…**](library.md#add-mods).

## Updates

See [Library → Update mods](library.md#update-mods). In short: **Check for updates** in the app,
or `wrmm update --check` and `wrmm update`.

## The optional Steam Web API key

Nothing requires a key. Without one the manager reads the Workshop's public web pages to find
items and Steam's public API for their details.

With a key, searches go through Steam's catalogue API instead. This is the more robust route (a
redesign of the Workshop web pages cannot break it) and a little faster.

- Get a key at <https://steamcommunity.com/dev/apikey> (**Settings → Get a key** opens the page).
  Steam only gives keys to accounts that have spent money on Steam, so GOG-only players usually
  cannot get one – which is why the manager does not depend on it.
- Enter it with **Settings → Enter key…** or `wrmm config set steam-api-key <key>`.
- On Windows the key is stored encrypted for your user account. On Linux it is kept in the
  settings file in the data folder **without encryption**; if you prefer, do not store it and
  provide it in the `WRMM_STEAM_API_KEY` environment variable instead.
- **Forget key** or `wrmm config set steam-api-key ""` removes it.

## Working offline

Everything the manager learns about Workshop items is cached. Without a connection you can still
manage the Library, switch profiles, and search the items it has seen before; only downloading and
update checks need Steam.

## What is sent to Steam

Search words, item ids, and – if you set one – your API key, to `api.steampowered.com` and
`steamcommunity.com`. SteamCMD talks to Valve's servers to download. Nothing else leaves your
computer, and nothing is sent anywhere else.
