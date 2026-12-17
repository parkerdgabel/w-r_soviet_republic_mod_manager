namespace Wrsr.ModManager.Core.Search

open System
open Wrsr.ModManager.Core

/// A range of characters to emphasise.
[<Struct>]
type HighlightSpan =
    { /// Offset of the first character.
      Start: int
      /// Number of characters.
      Length: int }

/// A short excerpt of a longer text with the matching words marked.
type Snippet =
    { /// The excerpt, with "…" where text was cut.
      Text: string
      /// Matches, relative to <c>Text</c>.
      Spans: HighlightSpan[] }

/// Marks the parts of a text that made it match a search.
[<RequireQualifiedAccess>]
module Highlight =

    let private matches (terms: string[]) (token: string) =
        terms |> Array.exists (fun term -> token = term || (term.Length >= 2 && token.StartsWith(term, StringComparison.Ordinal)))

    /// Finds the words of <paramref name="text"/> that match the given folded terms
    /// (normally <c>SearchResults.HighlightTerms</c>). Matching ignores case, accents and script.
    [<CompiledName("Spans")>]
    let spans (terms: string[]) (text: string) : HighlightSpan[] =
        let terms = if isNull terms then [||] else terms

        if terms.Length = 0 then
            [||]
        else
            Text.tokenizeWithSpans text
            |> Array.filter (fun t -> matches terms t.Token)
            |> Array.map (fun t -> { Start = t.Start; Length = t.Length })

    /// Cuts an excerpt of at most <paramref name="maxLength"/> characters around the first match
    /// (or from the start when nothing matches) and marks the matches inside it.
    [<CompiledName("Snippet")>]
    let snippet (terms: string[]) (text: string) (maxLength: int) : Snippet =
        let text = (if isNull text then "" else text).Replace('\n', ' ').Replace('\r', ' ')
        let all = spans terms text

        if text.Length <= maxLength then
            { Text = text; Spans = all }
        else
            let first = if all.Length > 0 then all[0].Start else 0
            // Start a little before the match, on a word boundary when one is near.
            let mutable start = max 0 (first - maxLength / 4)

            if start > 0 then
                match text.IndexOf(' ', start) with
                | space when space >= 0 && space < first -> start <- space + 1
                | _ -> ()

            let length = min maxLength (text.Length - start)
            let leading = if start > 0 then "…" else ""
            let trailing = if start + length < text.Length then "…" else ""
            let excerpt = leading + text.Substring(start, length).TrimEnd() + trailing

            let shifted =
                all
                |> Array.filter (fun s -> s.Start >= start && s.Start + s.Length <= start + length)
                |> Array.map (fun s ->
                    { Start = s.Start - start + leading.Length
                      Length = s.Length })

            { Text = excerpt; Spans = shifted }
