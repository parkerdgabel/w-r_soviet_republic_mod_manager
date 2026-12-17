module Wrsr.ModManager.Core.Tests.SearchIndexTests

open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Search
open Wrsr.ModManager.Core.Tests
open Wrsr.ModManager.Core.Tests.Samples

let private set (results: SearchResults) = ids results |> Set.ofList

let private facet (field: string) (results: SearchResults) =
    results.Facets
    |> Array.tryFind (fun f -> f.Field = field)
    |> Option.map (fun f -> f.Values |> Array.map (fun v -> v.Value, v.Count) |> Map.ofArray)
    |> Option.defaultValue Map.empty

[<Fact>]
let ``all words must match and title matches rank first`` () =
    Assert.Equal<uint64 list>([ 5UL; 1UL ], ids (search "tram depot"))

[<Fact>]
let ``an exact title wins`` () =
    Assert.Equal<uint64 list>([ 8UL ], ids (search "refinery complex"))
    Assert.Equal(5UL, (search "Tram depot small").Hits[0].Doc.Id)

[<Fact>]
let ``words match as prefixes while typing`` () =
    let results = search "loco"
    Assert.Equal<uint64 list>([ 4UL ], ids results)
    Assert.Contains("locomotive", results.HighlightTerms)
    Assert.Equal("", results.CorrectedQuery)

[<Fact>]
let ``typos are tolerated and reported`` () =
    let results = search "locomotve"
    Assert.Equal<uint64 list>([ 4UL ], ids results)
    Assert.Equal("locomotive", results.CorrectedQuery)
    Assert.Equal("refinery type:building", (search "refinary type:building").CorrectedQuery)

[<Fact>]
let ``typo tolerance is not used when the word exists`` () =
    // "tram" exists, so "trams"-like neighbours must not be pulled in through fuzziness.
    Assert.Equal("", (search "tram").CorrectedQuery)

[<Fact>]
let ``short words are never fuzzy`` () = Assert.Equal(0, (search "zik").Total)

[<Fact>]
let ``Latin finds Cyrillic and Cyrillic finds Latin`` () =
    Assert.Equal<Set<uint64>>(set (search "zil"), Set.ofList [ 2UL; 3UL; 6UL ])
    Assert.Equal<Set<uint64>>(set (search "зил"), Set.ofList [ 2UL; 3UL; 6UL ])
    Assert.Equal<Set<uint64>>(set (search "ivan"), Set.ofList [ 2UL; 3UL; 6UL ])

[<Fact>]
let ``accents are ignored`` () =
    Assert.Equal<uint64 list>([ 4UL ], ids (search "skoda"))
    Assert.Equal<uint64 list>([ 4UL ], ids (search "ŠKODA"))

[<Fact>]
let ``phrases require adjacent words in order`` () =
    Assert.Equal<uint64 list>([ 7UL ], ids (search "\"depot town\""))
    Assert.Empty (search "\"town depot\"").Hits

[<Fact>]
let ``negation removes matches`` () =
    Assert.Equal<Set<uint64>>(Set.ofList [ 2UL; 3UL ], set (search "zil -skin"))
    Assert.Equal(7, (search "-refinery").Total)

[<Fact>]
let ``words can be limited to a field`` () =
    Assert.Equal<uint64 list>([ 5UL ], ids (search "title:depot"))
    Assert.Equal<uint64 list>([ 7UL ], ids (search "desc:depot"))

[<Theory>]
[<InlineData("type:building", "1,5,8")>]
[<InlineData("type:vehicle,map", "2,3,4,7")>]
[<InlineData("-type:building", "2,3,4,6,7")>]
[<InlineData("tag:depot", "1,5")>]
[<InlineData("tag:loco", "4")>]
[<InlineData("author:railfan", "4,5")>]
[<InlineData("is:installed", "1,5,8")>]
[<InlineData("is:enabled", "1,8")>]
[<InlineData("is:disabled", "5")>]
[<InlineData("is:outdated", "5")>]
[<InlineData("-is:installed", "2,3,4,6,7")>]
[<InlineData("origin:steam", "8")>]
[<InlineData("origin:managed", "1,5")>]
[<InlineData("dlc:biomes", "4")>]
[<InlineData("size:>50mb", "2")>]
[<InlineData("updated:<2025", "7")>]
[<InlineData("subs:>=8000", "2,4,7")>]
[<InlineData("id:7,8", "7,8")>]
[<InlineData("7", "7")>]
[<InlineData("type:building is:enabled tram", "1,8")>]
[<InlineData("type:building is:enabled title:tram", "1")>]
let ``filters select the expected mods`` (raw: string, expected: string) =
    let wanted = expected.Split(',') |> Array.map uint64 |> Set.ofArray
    Assert.Equal<Set<uint64>>(wanted, set (search raw))

[<Fact>]
let ``with no text, the most subscribed come first`` () =
    Assert.Equal<uint64 list>([ 7UL; 2UL; 4UL; 1UL; 5UL; 3UL; 6UL; 8UL ], ids (search ""))

[<Fact>]
let ``explicit sorting`` () =
    Assert.Equal<uint64 list>([ 4UL; 8UL; 7UL; 5UL; 1UL; 2UL; 6UL; 3UL ], ids (search "sort:name"))
    Assert.Equal<uint64 list>([ 3UL; 6UL; 2UL; 1UL; 5UL; 7UL; 8UL; 4UL ], ids (search "sort:name-desc"))
    let byUpdate = ids (search "sort:updated")
    Assert.Equal(2UL, List.head byUpdate)
    Assert.Equal(7UL, List.last byUpdate)
    Assert.Equal(2UL, (search "sort:size").Hits[0].Doc.Id)
    Assert.Equal<uint64 list>([ 6UL; 3UL; 2UL ], ids (search "zil sort:subs-asc"))

[<Fact>]
let ``paging returns a window and the full total`` () =
    let page = index.Search("", now, 2, 3)
    Assert.Equal<uint64 list>([ 4UL; 1UL; 5UL ], ids page)
    Assert.Equal(8, page.Total)
    Assert.Equal(2, page.Offset)
    Assert.Empty (index.Search("", now, 100, 3)).Hits
    Assert.Empty (index.Search("", now, -5, 0)).Hits

[<Fact>]
let ``facets count results per value`` () =
    let results = search "zil"
    Assert.Equal<Map<string, int>>(Map.ofList [ "vehicle", 2; "vehicle-skin", 1 ], facet "type" results)
    Assert.Equal<Map<string, int>>(Map.ofList [ "Cargo road vehicle", 2 ], facet "tag" results)
    Assert.Equal<Map<string, int>>(Map.ofList [ "Ivan", 2; "Иван", 1 ], facet "author" results)

[<Fact>]
let ``a facet ignores its own filter so other values stay selectable`` () =
    let results = search "type:building"
    Assert.Equal(3, results.Total)
    Assert.Equal<Map<string, int>>(Map.ofList [ "building", 3; "vehicle", 3; "vehicle-skin", 1; "map", 1 ], facet "type" results)
    // …but other facets are restricted by it.
    Assert.Equal<Map<string, int>>(Map.ofList [ "installed", 3; "enabled", 2; "disabled", 1; "outdated", 1 ], facet "is" results)
    Assert.Equal<Map<string, int>>(Map.ofList [ "managed", 2; "steam", 1 ], facet "origin" results)

    let selected = results.Facets |> Array.find (fun f -> f.Field = "type")
    Assert.True (selected.Values |> Array.find (fun v -> v.Value = "building")).Selected
    Assert.False (selected.Values |> Array.find (fun v -> v.Value = "vehicle")).Selected

[<Fact>]
let ``category tags are left out of the tag facet`` () =
    let tags = facet "tag" (search "")
    Assert.Equal(2, tags["Depot"])
    Assert.False(tags.ContainsKey "Building")
    Assert.False(tags.ContainsKey "Vehicle skin")
    Assert.Equal<Map<string, int>>(Map.ofList [ "Biomes", 1 ], facet "dlc" (search ""))

[<Fact>]
let ``nothing found gives an empty, well-formed result`` () =
    let results = search "xyzzyqq"
    Assert.Equal(0, results.Total)
    Assert.Empty results.Hits
    Assert.Equal("", results.CorrectedQuery)

[<Fact>]
let ``an empty index can be searched`` () =
    Assert.Equal(0, SearchIndex.Empty.Search("tram type:building", now, 0, 10).Total)
    Assert.Equal(0, SearchIndex.Empty.Count)

[<Fact>]
let ``TryFind looks mods up by id`` () =
    let mutable found = Unchecked.defaultof<SearchDoc>
    Assert.True(index.TryFind(4UL, &found))
    Assert.Equal("Electric locomotive ChS2", found.Title)
    Assert.False(index.TryFind(999UL, &found))

[<Fact>]
let ``documents merge installed and workshop data`` () =
    let m = { installed 10UL "local title" ModCategory.Unknown ModOrigin.Managed true with Description = "[b]Local[/b] text" }
    let w = { workshop 10UL "Workshop title" ModCategory.Vehicle [ "Bus" ] [] with Subscriptions = 77L }
    let d = SearchDoc.ofBoth m w true false
    Assert.Equal("Workshop title", d.Title)
    Assert.Equal("Local text", d.Description)
    Assert.Equal(ModCategory.Vehicle, d.Category)
    Assert.True(d.Installed && d.Enabled && d.Outdated && d.InWorkshop)
    Assert.Equal(77L, d.Subscriptions)
    Assert.Contains("Bus", d.Tags)
    Assert.False (SearchDoc.ofWorkshop w).Installed
    Assert.False (SearchDoc.ofInstalled m).InWorkshop

[<Property>]
let ``any query runs and every hit satisfies the page bounds`` (raw: FsCheck.NonNull<string>, offset: int, limit: int) =
    let results = index.Search(raw.Get, now, offset, limit)
    results.Hits.Length <= max 0 limit && results.Total <= index.Count && results.Hits.Length <= results.Total

[<Property>]
let ``adding a word never increases the number of results`` (word: FsCheck.NonEmptyString) =
    let clean = word.Get.Replace("\"", "").Replace(":", "").Replace("-", "")
    (search ("tram " + clean)).Total <= (search "tram").Total
