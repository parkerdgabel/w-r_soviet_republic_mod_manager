module Wrsr.ModManager.Core.Tests.BBCodeTests

open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core

[<Fact>]
let ``plain text passes through`` () =
    Assert.Equal("Just words.", BBCode.toPlainText "Just words.")
    Assert.Equal("", BBCode.toPlainText null)

[<Fact>]
let ``inline styles become run flags`` () =
    let runs = BBCode.toRuns "a [b]bold [i]both[/i][/b] [u]under[/u] [strike]gone[/strike]"
    let find text = runs |> Array.find (fun r -> r.Text = text)
    Assert.True (find "bold ").Bold
    Assert.False (find "bold ").Italic
    Assert.True((find "both").Bold && (find "both").Italic)
    Assert.True (find "under").Underline
    Assert.True (find "gone").Strike
    Assert.False (find "a ").Bold

[<Fact>]
let ``headings and lists become lines`` () =
    let text = BBCode.toPlainText "[h1]Title[/h1]Intro[list][*]One[*]Two[/list]End"
    Assert.Equal("Title\nIntro\n• One\n• Two\nEnd", text)
    let heading = BBCode.toRuns "[h2]Title[/h2]" |> Array.find (fun r -> r.Text.StartsWith "Title")
    Assert.Equal(2, heading.Heading)
    Assert.True heading.Bold

[<Fact>]
let ``links keep their target`` () =
    let named = BBCode.toRuns "[url=https://example.org/x]the page[/url]" |> Array.find (fun r -> r.Text = "the page")
    Assert.Equal("https://example.org/x", named.Url)
    let bare = BBCode.toRuns "[url]https://example.org/y[/url]" |> Array.find (fun r -> r.Url <> "")
    Assert.Equal("https://example.org/y", bare.Url)
    Assert.Equal("https://example.org/y", bare.Text)

[<Fact>]
let ``images and videos become links`` () =
    let runs = BBCode.toRuns "[img]https://example.org/a.png[/img] [previewyoutube=abc123;full][/previewyoutube]"
    Assert.Contains(runs, (fun r -> r.Text = "[image]" && r.Url = "https://example.org/a.png"))
    Assert.Contains(runs, (fun r -> r.Url = "https://www.youtube.com/watch?v=abc123"))
    Assert.DoesNotContain("a.png", BBCode.toPlainText "[img]https://example.org/a.png[/img]")

[<Fact>]
let ``unknown tags and noparse content stay literal`` () =
    Assert.Equal("Version [1.2.0.9] ok", BBCode.toPlainText "Version [1.2.0.9] ok")
    Assert.Equal("use [b]this[/b]", BBCode.toPlainText "[noparse]use [b]this[/b][/noparse]")
    Assert.Equal("a [ b", BBCode.toPlainText "a [ b")

[<Fact>]
let ``tables are flattened row by row`` () =
    Assert.Equal("A | B\n1 | 2", BBCode.toPlainText "[table][tr][th]A[/th][th]B[/th][/tr][tr][td]1[/td][td]2[/td][/tr][/table]")

[<Property>]
let ``never throws on arbitrary input`` (input: FsCheck.NonNull<string>) =
    BBCode.toRuns input.Get |> Array.forall (fun r -> not (isNull r.Text) && not (isNull r.Url))
