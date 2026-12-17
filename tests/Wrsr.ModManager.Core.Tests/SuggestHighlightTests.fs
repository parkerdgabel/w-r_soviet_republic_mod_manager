module Wrsr.ModManager.Core.Tests.SuggestHighlightTests

open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core.Search
open Wrsr.ModManager.Core.Tests.Samples

let private complete (input: string) = Suggest.complete index input [ "tram depot"; "zil sort:subs"; "type:map" ] 8

let private texts (input: string) = complete input |> Array.map (fun s -> s.Text) |> List.ofArray

[<Fact>]
let ``an empty box offers recent searches`` () =
    let suggestions = complete ""
    Assert.Equal<string list>([ "tram depot"; "zil sort:subs"; "type:map" ], suggestions |> Array.map (fun s -> s.Text) |> List.ofArray)
    Assert.All(suggestions, (fun s -> Assert.Equal(SuggestionKind.History, s.Kind)))

[<Fact>]
let ``field names are completed`` () =
    let first = (complete "ty")[0]
    Assert.Equal("type:", first.Text)
    Assert.Equal(SuggestionKind.Field, first.Kind)
    Assert.NotEqual<string>("", first.Detail)

[<Fact>]
let ``field values are completed`` () =
    Assert.Equal<string list>([ "type:building "; "type:building-skin " ], texts "type:bu")
    Assert.Equal(Query.stateValues.Length, (complete "is:").Length)
    Assert.Contains("sort:updated ", texts "sort:u")
    Assert.Contains("origin:managed ", texts "origin:")

[<Fact>]
let ``tags and authors come from the indexed mods, with counts`` () =
    let depot = (complete "tag:dep")[0]
    Assert.Equal("tag:Depot ", depot.Text)
    Assert.Equal("2 mods", depot.Detail)
    Assert.Equal<string list>([ "tag:\"Cargo road vehicle\" " ], texts "tag:cargo")
    Assert.Contains("author:Railfan ", texts "author:r")
    // A later word of a multi-word tag also matches.
    Assert.Contains("tag:\"Electric locomotive\" ", texts "tag:loco")

[<Fact>]
let ``only the word being typed is replaced`` () =
    Assert.Equal("tram type:vehicle ", (texts "tram type:v")[0])
    Assert.Equal("-type:building ", (texts "-type:b")[0])
    Assert.Equal("type:building,vehicle ", (texts "type:building,v")[0])

[<Fact>]
let ``words and titles are suggested`` () =
    let suggestions = complete "loco"
    Assert.Contains(suggestions, (fun s -> s.Kind = SuggestionKind.Term && s.Text = "locomotive "))
    Assert.Contains(suggestions, (fun s -> s.Kind = SuggestionKind.Title && s.Text = "\"Electric locomotive ChS2\""))

[<Fact>]
let ``matching history is offered while typing`` () =
    Assert.Contains(complete "zi", (fun s -> s.Kind = SuggestionKind.History && s.Text = "zil sort:subs"))

[<Fact>]
let ``the limit is respected and null is accepted`` () =
    Assert.True((Suggest.complete index "t" null 3).Length <= 3)
    Assert.Empty(Suggest.complete index null null 5)

[<Property>]
let ``completion never throws`` (input: FsCheck.NonNull<string>) = (complete input.Get).Length <= 8

[<Fact>]
let ``highlight marks matching words in any script`` () =
    let text = "ZiL-130 и ЗИЛ"
    let spans = Highlight.spans [| "zil" |] text
    Assert.Equal<string list>([ "ZiL"; "ЗИЛ" ], spans |> Array.map (fun s -> text.Substring(s.Start, s.Length)) |> List.ofArray)

[<Fact>]
let ``highlight marks words the query is a prefix of`` () =
    let text = "Electric Locomotive"
    let span = Assert.Single(Highlight.spans [| "loco" |] text)
    Assert.Equal("Locomotive", text.Substring(span.Start, span.Length))
    Assert.Empty(Highlight.spans [||] text)
    Assert.Empty(Highlight.spans null text)

[<Fact>]
let ``snippet centres on the first match`` () =
    let text = String.replicate 40 "filler words " + "the refinery sits here " + String.replicate 40 "more filler "
    let snippet = Highlight.snippet [| "refinery" |] text 80
    Assert.StartsWith("…", snippet.Text)
    Assert.EndsWith("…", snippet.Text)
    Assert.True(snippet.Text.Length <= 82)
    let span = Assert.Single snippet.Spans
    Assert.Equal("refinery", snippet.Text.Substring(span.Start, span.Length))

[<Fact>]
let ``snippet of a short text is the text itself`` () =
    let snippet = Highlight.snippet [| "tram" |] "A tram\ndepot" 80
    Assert.Equal("A tram depot", snippet.Text)
    Assert.Equal(2, snippet.Spans[0].Start)

[<Property>]
let ``snippet spans always lie inside the snippet`` (text: FsCheck.NonNull<string>, size: FsCheck.PositiveInt) =
    let snippet = Highlight.snippet [| "a"; "e"; "th" |] text.Get (size.Get + 4)
    snippet.Spans |> Array.forall (fun s -> s.Start >= 0 && s.Start + s.Length <= snippet.Text.Length)
