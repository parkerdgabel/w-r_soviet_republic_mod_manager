# Search

One search language is used everywhere: the search box in the desktop app, `wrmm list` and
`wrmm search`. Type plain words and it does the sensible thing; add filters when you want to be
precise.

## The basics

| You type | You get |
|---|---|
| `tram depot` | Mods that mention **both** words, best matches first |
| `"bus station"` | That exact phrase |
| `tram -skin` | Mentions *tram* but **not** *skin* |
| `tatr` | Words that *start* with what you typed (Tatra…) – results as you type |
| `tarta` | Spelling mistakes are forgiven: finds *Tatra* |
| `zil`, `skoda` | Latin letters find Cyrillic and accented titles (*ЗИЛ*, *Škoda*) |

Upper and lower case never matter.

Matches in the title count most, then tags, then the author, then the description; between
otherwise equal matches, the more popular mod comes first. The matched words are highlighted in
the results. Typing a mod's id finds exactly that mod.

## Filters

A filter is `name:value`, with no space after the colon. Filters and words can be mixed in any
order: `type:vehicle tram is:enabled`.

| Filter | Finds | Examples |
|---|---|---|
| `type:` | One kind of mod: `building`, `vehicle`, `map`, `building-skin`, `vehicle-skin`, `script`, `text`, `editor-element` | `type:vehicle` |
| `tag:` | A Workshop tag, such as the kind of vehicle or building | `tag:tram`, `tag:"personal car"` |
| `author:` | Mods by an author (part of the name is enough) | `author:tigrovica` |
| `is:` | A state: `installed`, `enabled`, `disabled`, `outdated`, `missing-deps`, `plugin`, `problem` | `is:outdated` |
| `origin:` | Where the mod came from: `steam`, `managed`, `local`, `pack` | `origin:steam` |
| `dlc:` | Mods that need a paid DLC whose name contains the word | `dlc:biomes` |
| `size:` | Size on disk or on the Workshop; units `kb`, `mb`, `gb` | `size:>50mb`, `size:<=2gb` |
| `updated:` | When the mod last changed (see below) | `updated:30d`, `updated:>=2026-01` |
| `subs:` | Number of Workshop subscribers | `subs:>10000` |
| `title:` | The word must be in the title | `title:depot` |
| `desc:` | The word must be in the description | `desc:realistic` |
| `id:` | Specific items by id | `id:2096038128` |
| `sort:` | Order of the results (see below) | `sort:updated` |

**Either-or:** separate values with a comma – `type:building,vehicle` finds both kinds.

**Not:** put a minus in front – `-type:vehicle-skin`, `-is:enabled`.

**Comparisons:** `size:`, `subs:` and `updated:` accept `>`, `>=`, `<` and `<=`.

**Quotes** keep a value with spaces together: `tag:"cargo station"`, `author:"comrade ivan"`.

The meaning of the `is:` values:

| | |
|---|---|
| `is:installed` | In your Library (useful when searching the Workshop) |
| `is:enabled` / `is:disabled` | Loaded by the game or not |
| `is:outdated` | A newer version is on the Workshop |
| `is:missing-deps` | Requires mods that are missing or switched off |
| `is:plugin` | Contains program code (DLL files) |
| `is:problem` | Something is wrong with the mod's folder ([codes](troubleshooting.md#health-check-codes)) |

### Dates

`updated:` understands periods and ages.

| You type | Meaning |
|---|---|
| `updated:2026` | Changed during 2026 |
| `updated:2026-03` | Changed during March 2026 |
| `updated:>=2026-01` | Changed since January 2026 |
| `updated:<2024` | Not changed since before 2024 |
| `updated:30d` | Changed in the last 30 days (also `2w`, `6m`, `1y`) |
| `updated:>1y` | **Not** changed for more than a year |

For ages, think of the value as "how old": `updated:30d` is at most 30 days old, `updated:>1y`
is older than a year.

### Sorting

`sort:` takes `relevance` (the default when you typed words), `name`, `updated`, `created`, `subs`,
`rating` and `size`. In the app, the sort box above the results does the same.

When searching the **Workshop**, Steam does the ordering, and it offers `relevance`, `updated`,
`created` and `subs`. The other orders apply to Library searches only.

## Mistyped filters

A filter name that does not exist is not silently dropped. It is searched as ordinary text and
you are told:

```console
$ wrmm list tpye:vehicle
'tpye:' is not a search field, so 'tpye:vehicle' was searched as text.
No mods match. Check the spelling, drop a filter, or search another scope with --scope.
```

Several alternative names are understood, so you rarely need to remember the exact one:
`category:` and `kind:` for `type:`, `by:` for `author:`, `source:` for `origin:`, `name:` for
`title:`, `description:` for `desc:`, `subscribers:` for `subs:`, `date:` for `updated:`, and
`order:` for `sort:`.

## Where a search looks

| | Library | Workshop |
|---|---|---|
| **App** | The **Library** page. Filters as you type. | The **Browse Workshop** page. Press Enter to search. |
| **Command line** | `wrmm list <query>` or `wrmm search --scope library <query>` | `wrmm search <query>` |

`wrmm search --scope all <query>` searches both and ranks the results together.

**Library** searches are instant and work offline.

**Workshop** searches ask Steam. Steam itself understands the words, `type:`, `tag:` and `sort:`;
every other filter is applied by the manager to each page of results Steam returns. So
`tram size:<20mb` gives you the small mods among each page of tram results – page on (**Next**, or
`--page 2`) to see more.

Everything the manager has seen on the Workshop is remembered, so when Steam cannot be reached a
Workshop search still answers from that memory and says that it did.

## Extras in the desktop app

- **Suggestions.** While you type, the box offers earlier searches, filter names, their values
  (`type:` → the eight kinds, and so on), and matching words and titles. Arrow down and Enter to
  accept.
- **Filter panel.** Every tick box has a live count. Ticking boxes edits the query for you, so you
  can learn the syntax by watching the search box.
- **Did you mean.** When the spelling had to be corrected to find anything, the page says which
  spelling it searched for. (`wrmm` prints `Showing results for …`.)
- **Recent and saved searches.** The button at the end of the search box lists your recent
  searches and lets you save the current one under a name.
- **Keyboard.** `Ctrl+K` or `Ctrl+F` jumps to the search box from anywhere; `Enter` searches or
  accepts the highlighted suggestion.

## Recipes

| Goal | Query |
|---|---|
| What can I update? | `is:outdated` |
| What is broken? | `is:problem` or `is:missing-deps` |
| My biggest mods | `sort:size` |
| Enabled vehicles, biggest first | `type:vehicle is:enabled sort:size` |
| Everything Steam loads by itself | `origin:steam` |
| Mods I have not adopted yet | `origin:local` |
| Mods with program code | `is:plugin` |
| Abandoned mods | `updated:>3y` |
| Popular new buildings on the Workshop | `type:building updated:6m sort:subs` |
| Trams that are not skins | `tram -type:vehicle-skin` |
| Mods that need the Biomes DLC | `dlc:biomes` |
