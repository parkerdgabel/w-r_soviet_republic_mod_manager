module Wrsr.ModManager.Core.Tests.TextTests

open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core

[<Theory>]
[<InlineData("Škoda", "skoda")>]
[<InlineData("ЗИЛ", "zil")>]
[<InlineData("КамАЗ", "kamaz")>]
[<InlineData("Жигули", "zhiguli")>]
[<InlineData("Straße", "strasse")>]
[<InlineData("Łódź", "lodz")>]
[<InlineData("", "")>]
let ``fold lower-cases, strips accents and transliterates`` (input: string, expected: string) =
    Assert.Equal(expected, Text.fold input)

[<Fact>]
let ``fold accepts null`` () = Assert.Equal("", Text.fold null)

[<Fact>]
let ``tokenize splits on punctuation and keeps original positions`` () =
    let spans = Text.tokenizeWithSpans "ZiL-130 (ЗИЛ)"
    Assert.Equal<string[]>([| "zil"; "130"; "zil" |], spans |> Array.map (fun s -> s.Token))
    Assert.Equal("ЗИЛ", "ZiL-130 (ЗИЛ)".Substring(spans[2].Start, spans[2].Length))

[<Theory>]
[<InlineData("tram", "tram", 0)>]
[<InlineData("tram", "tran", 1)>]
[<InlineData("tram", "trma", 1)>]
[<InlineData("tram", "trams", 1)>]
[<InlineData("depot", "deopt", 1)>]
[<InlineData("locomotive", "lokomotiv", 2)>]
let ``editDistance counts single edits and swaps`` (a: string, b: string, expected: int) =
    Assert.Equal(expected, Text.editDistance a b 3)

[<Fact>]
let ``editDistance stops at the limit`` () =
    Assert.Equal(2, Text.editDistance "tram" "locomotive" 1)
    Assert.Equal(3, Text.editDistance "abcdef" "uvwxyz" 2)

[<Property>]
let ``editDistance is symmetric`` (a: FsCheck.NonNull<string>, b: FsCheck.NonNull<string>) =
    Text.editDistance a.Get b.Get 3 = Text.editDistance b.Get a.Get 3

[<Property>]
let ``editDistance to itself is zero`` (a: FsCheck.NonNull<string>) = Text.editDistance a.Get a.Get 2 = 0

[<Property>]
let ``fold is idempotent`` (a: FsCheck.NonNull<string>) =
    let once = Text.fold a.Get
    Text.fold once = once

[<Property>]
let ``token spans always lie inside the text`` (a: FsCheck.NonNull<string>) =
    Text.tokenizeWithSpans a.Get
    |> Array.forall (fun s -> s.Start >= 0 && s.Length > 0 && s.Start + s.Length <= a.Get.Length)

[<Theory>]
[<InlineData(0L, "0 B")>]
[<InlineData(1023L, "1023 B")>]
[<InlineData(1536L, "1.5 KB")>]
[<InlineData(83886080L, "80 MB")>]
let ``formatSize is readable`` (bytes: int64, expected: string) = Assert.Equal(expected, Text.formatSize bytes)
