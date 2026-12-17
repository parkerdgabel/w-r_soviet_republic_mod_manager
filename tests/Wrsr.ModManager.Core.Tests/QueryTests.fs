module Wrsr.ModManager.Core.Tests.QueryTests

open System
open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Search
open Wrsr.ModManager.Core.Tests

let private parse (raw: string) = Query.parse raw Samples.now

let private onlyFilter (raw: string) =
    let q = parse raw
    Assert.Empty q.Warnings
    Assert.Single(q.Filters)

[<Fact>]
let ``plain words become terms`` () =
    let q = parse "Tram  DEPOT"
    Assert.Equal<string[][]>([| [| "tram" |]; [| "depot" |] |], q.Terms |> Array.map (fun t -> t.Tokens))
    Assert.All(q.Terms, (fun t -> Assert.False(t.Negated || t.IsPhrase)))
    Assert.Empty q.Filters
    Assert.False(Query.isEmpty q)
    Assert.True(Query.isEmpty (parse "   "))
    Assert.True(Query.isEmpty (parse null))

[<Fact>]
let ``quotes make phrases and minus negates`` () =
    let q = parse "\"tram depot\" -skin -\"red star\""
    Assert.True q.Terms[0].IsPhrase
    Assert.Equal<string[]>([| "tram"; "depot" |], q.Terms[0].Tokens)
    Assert.True q.Terms[1].Negated
    Assert.True(q.Terms[2].Negated && q.Terms[2].IsPhrase)

[<Fact>]
let ``a hyphenated word needs both of its parts`` () =
    let q = parse "zil-130"
    Assert.Equal<string[][]>([| [| "zil" |]; [| "130" |] |], q.Terms |> Array.map (fun t -> t.Tokens))

[<Fact>]
let ``type filter accepts slugs, aliases and lists`` () =
    Assert.Equal(QueryFilter.Category [| ModCategory.Building |], (onlyFilter "type:building").Filter)
    Assert.Equal(QueryFilter.Category [| ModCategory.Landscape |], (onlyFilter "category:maps").Filter)
    Assert.Equal(QueryFilter.Category [| ModCategory.BuildingSkin; ModCategory.VehicleSkin |], (onlyFilter "type:building-skin,vskin").Filter)
    Assert.True (onlyFilter "-type:script").Negated

[<Fact>]
let ``quoted values may contain spaces`` () =
    Assert.Equal(QueryFilter.Tag [| "cargo road vehicle" |], (onlyFilter "tag:\"Cargo road vehicle\"").Filter)
    Assert.Equal(QueryFilter.Author [| "some one"; "other" |], (onlyFilter "author:\"Some One\",other").Filter)

[<Theory>]
[<InlineData("is:enabled", StateFlag.Enabled)>]
[<InlineData("is:disabled", StateFlag.Disabled)>]
[<InlineData("is:outdated", StateFlag.Outdated)>]
[<InlineData("is:missing-deps", StateFlag.MissingDependencies)>]
[<InlineData("has:plugin", StateFlag.Plugin)>]
[<InlineData("is:installed", StateFlag.Installed)>]
let ``state filters`` (raw: string, flag: StateFlag) =
    Assert.Equal(QueryFilter.State flag, (onlyFilter raw).Filter)

[<Fact>]
let ``size and subscriber comparisons`` () =
    Assert.Equal(QueryFilter.Size(50L * 1048576L + 1L, Int64.MaxValue), (onlyFilter "size:>50mb").Filter)
    Assert.Equal(QueryFilter.Size(0L, 1073741824L), (onlyFilter "size:<=1gb").Filter)
    Assert.Equal(QueryFilter.Size(2048L, Int64.MaxValue), (onlyFilter "size:2kb").Filter)
    Assert.Equal(QueryFilter.Subscribers(1001L, Int64.MaxValue), (onlyFilter "subs:>1000").Filter)
    Assert.Equal(QueryFilter.Subscribers(0L, 4999L), (onlyFilter "subs:<5k").Filter)

[<Fact>]
let ``dates accept periods and relative ages`` () =
    let utc = Samples.utc
    Assert.Equal(QueryFilter.Updated(utc 2026 1 1, utc 2027 1 1), (onlyFilter "updated:2026").Filter)
    Assert.Equal(QueryFilter.Updated(utc 2026 2 1, DateTimeOffset.MaxValue), (onlyFilter "updated:>2026-01").Filter)
    Assert.Equal(QueryFilter.Updated(utc 2026 1 1, DateTimeOffset.MaxValue), (onlyFilter "updated:>=2026-01").Filter)
    Assert.Equal(QueryFilter.Updated(DateTimeOffset.MinValue, utc 2026 1 15), (onlyFilter "updated:<2026-01-15").Filter)
    Assert.Equal(QueryFilter.Updated(Samples.now.AddDays -30.0, DateTimeOffset.MaxValue), (onlyFilter "updated:30d").Filter)
    Assert.Equal(QueryFilter.Updated(DateTimeOffset.MinValue, Samples.now.AddYears -1), (onlyFilter "updated:>1y").Filter)

[<Fact>]
let ``sort is taken from the query`` () =
    let q = parse "tram sort:updated"
    Assert.Equal(SortKey.Updated, q.Sort)
    Assert.True(q.SortDescending && q.HasExplicitSort)
    Assert.False (parse "sort:name").SortDescending
    Assert.True (parse "sort:name-desc").SortDescending
    Assert.False (parse "sort:size-asc").SortDescending
    Assert.False (parse "tram").HasExplicitSort

[<Fact>]
let ``field-scoped words`` () =
    let q = parse "title:zil desc:refinery"
    Assert.Equal(TextField.Title, q.Terms[0].Field)
    Assert.Equal(TextField.Description, q.Terms[1].Field)

[<Fact>]
let ``unknown fields and bad values are searched or reported, never fatal`` () =
    let unknown = parse "colour:red"
    Assert.Single unknown.Warnings |> ignore
    Assert.Equal<string[][]>([| [| "colour" |]; [| "red" |] |], unknown.Terms |> Array.map (fun t -> t.Tokens))

    let bad = parse "type:spaceship size:huge updated:yesterday is:purple sort:sideways"
    Assert.Equal(5, bad.Warnings.Length)
    Assert.Empty bad.Filters

    // A URL is not a field.
    Assert.Empty (parse "https://example.org").Filters

[<Fact>]
let ``an unfinished filter is ignored while typing`` () =
    let q = parse "tram type:"
    Assert.Empty q.Filters
    Assert.Empty q.Warnings
    Assert.Single q.Terms |> ignore

[<Fact>]
let ``setFilter adds and removes one value, leaving the rest alone`` () =
    Assert.Equal("tram type:building", Query.setFilter "tram" "type" "building" true)
    Assert.Equal("tram type:building", Query.setFilter "tram type:building" "type" "building" true)
    Assert.Equal("tram type:vehicle", Query.setFilter "tram type:building type:vehicle" "category" "building" false)
    Assert.Equal("tag:\"Cargo road vehicle\"", Query.setFilter "" "tag" "Cargo road vehicle" true)
    Assert.Equal("zil", Query.setFilter "zil tag:\"Cargo road vehicle\"" "tag" "cargo road vehicle" false)

[<Fact>]
let ``setSort replaces the sort word`` () =
    Assert.Equal("tram sort:updated", Query.setSort "tram sort:name" SortKey.Updated)
    Assert.Equal("tram", Query.setSort "tram sort:name" SortKey.Relevance)
    Assert.Equal("sort:subs", Query.setSort "" SortKey.Subscriptions)

[<Property>]
let ``parsing any text succeeds and keeps the raw input`` (raw: FsCheck.NonNull<string>) =
    let q = parse raw.Get
    q.Raw = raw.Get && q.Terms |> Array.forall (fun t -> t.Tokens.Length > 0)

[<Property>]
let ``setFilter round-trips through the parser`` (onFirst: bool) =
    let raw = Query.setFilter "depot" "type" "vehicle" onFirst
    let q = parse raw
    (q.Filters.Length = (if onFirst then 1 else 0)) && q.Terms.Length = 1
