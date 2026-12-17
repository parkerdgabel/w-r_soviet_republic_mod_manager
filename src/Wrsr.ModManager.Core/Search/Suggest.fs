namespace Wrsr.ModManager.Core.Search

open System
open Wrsr.ModManager.Core

/// What a suggestion completes.
type SuggestionKind =
    /// A query the user ran before.
    | History = 0
    /// A field name such as <c>type:</c>.
    | Field = 1
    /// A value for the field being typed.
    | Value = 2
    /// A word that occurs in the indexed mods.
    | Term = 3
    /// The title of a mod.
    | Title = 4

/// One autocomplete entry.
type Suggestion =
    { /// The complete query text to use when the suggestion is accepted.
      Text: string
      /// Short text shown in the list.
      Display: string
      /// Secondary text (a count, or what the field does).
      Detail: string
      /// What kind of completion this is.
      Kind: SuggestionKind }

/// Autocomplete for the search box.
[<RequireQualifiedAccess>]
module Suggest =

    let private fieldHelp =
        dict
            [ "type", "category: building, vehicle, map…"
              "tag", "Workshop tag"
              "author", "author name"
              "is", "state: enabled, outdated…"
              "origin", "steam, managed, local, pack"
              "dlc", "required DLC"
              "size", "size:>50mb"
              "updated", "updated:>2026-01 or updated:30d"
              "subs", "subs:>1000"
              "title", "word in the title only"
              "desc", "word in the description only"
              "id", "Workshop item id"
              "sort", "relevance, updated, subs, size, name…" ]

    let private quote (value: string) =
        if value |> Seq.exists (fun c -> Char.IsWhiteSpace c || c = ',') then "\"" + value + "\"" else value

    /// Start of the word the caret is in, treating quoted sections as part of the word.
    let private currentWordStart (text: string) : int =
        let mutable start = 0
        let mutable inQuote = false

        for i in 0 .. text.Length - 1 do
            if text[i] = '"' then
                inQuote <- not inQuote
            elif Char.IsWhiteSpace text[i] && not inQuote then
                start <- i + 1

        start

    let private valuesWithCounts (index: SearchIndex) (selector: SearchDoc -> seq<string>) =
        index.Documents
        |> Seq.collect (fun d -> Seq.distinct (selector d))
        |> Seq.filter (fun v -> not (String.IsNullOrWhiteSpace v))
        |> Seq.countBy id
        |> Seq.sortBy (fun (v, n) -> -n, v)
        |> Seq.toArray

    /// Suggests completions for the text typed so far (the caret is assumed to be at the end).
    /// <paramref name="history"/> holds earlier queries, most recent first.
    [<CompiledName("Complete")>]
    let complete (index: SearchIndex) (input: string) (history: seq<string>) (limit: int) : Suggestion[] =
        let input = if isNull input then "" else input
        let history = if isNull (box history) then Seq.empty else history
        let results = ResizeArray<Suggestion>()

        let add text display detail kind =
            if not (results.Exists(fun s -> String.Equals(s.Text, text, StringComparison.OrdinalIgnoreCase))) then
                results.Add
                    { Text = text
                      Display = display
                      Detail = detail
                      Kind = kind }

        if String.IsNullOrWhiteSpace input then
            for h in history |> Seq.truncate limit do
                add h h "" SuggestionKind.History
        else
            let start = currentWordStart input
            let head = input.Substring(0, start)
            let word = input.Substring start
            let negated = word.StartsWith "-"
            let body = if negated then word.Substring 1 else word
            let prefix = head + (if negated then "-" else "")
            let colon = body.IndexOf ':'
            let field = if colon > 0 then Query.canonicalField (body.Substring(0, colon)) else ""

            if field <> "" then
                // Completing a value: type:bu → type:building
                let typed = body.Substring(colon + 1).Replace("\"", "")
                let lastComma = typed.LastIndexOf ','
                let earlier = if lastComma >= 0 then typed.Substring(0, lastComma + 1) else ""
                let partial = Text.fold (if lastComma >= 0 then typed.Substring(lastComma + 1) else typed)

                let offer (values: seq<string * string>) =
                    for (value, detail) in values do
                        let folded = Text.fold value

                        if results.Count < limit && (partial = "" || folded.StartsWith partial || folded.Contains(" " + partial)) then
                            add (prefix + field + ":" + earlier + quote value + " ") value detail SuggestionKind.Value

                let counted (values: (string * int)[]) =
                    values |> Seq.map (fun (v, n) -> v, (if n = 1 then "1 mod" else $"{n} mods"))

                match field with
                | "type" ->
                    offer (ModCategory.all |> Seq.filter (fun c -> c <> ModCategory.Unknown) |> Seq.map (fun c -> ModCategory.slug c, ModCategory.displayName c))
                | "is" -> offer (Query.stateValues |> Seq.map (fun v -> v, ""))
                | "origin" -> offer (Query.originValues |> Seq.map (fun v -> v, ""))
                | "sort" -> offer (Query.sortValues |> Seq.map (fun v -> v, ""))
                | "tag" -> offer (counted (valuesWithCounts index (fun d -> d.Tags)))
                | "author" -> offer (counted (valuesWithCounts index (fun d -> [ d.Author ])))
                | "dlc" -> offer (counted (valuesWithCounts index (fun d -> d.RequiredDlc)))
                | _ -> ()
            elif body <> "" && not (body.Contains '"') then
                let folded = Text.fold body

                // Field names: "ty" → "type:"
                for name in Query.fields do
                    if results.Count < 3 && name.StartsWith(folded, StringComparison.Ordinal) then
                        add (prefix + name + ":") (name + ":") fieldHelp[name] SuggestionKind.Field

                // Titles containing a word that starts with what was typed, best known first.
                let wholeInput = Text.fold input

                let titles =
                    index.Documents
                    |> Seq.filter (fun d ->
                        let title = Text.fold d.Title
                        title.StartsWith wholeInput || Text.tokenize d.Title |> Array.exists (fun t -> t.StartsWith folded))
                    |> Seq.sortBy (fun d -> (if (Text.fold d.Title).StartsWith wholeInput then 0 else 1), -d.Subscriptions, d.Title)
                    |> Seq.truncate 5

                // Words: "loco" → "locomotive"
                let words =
                    index.PrefixMatches(folded, 200)
                    |> Array.filter (fun term -> term <> folded)
                    |> Array.sortBy (fun term -> -index.DocumentFrequency[term], term)
                    |> Array.truncate 4

                for term in words do
                    let shown = match index.SurfaceForms.TryGetValue term with | true, s -> s.ToLowerInvariant() | _ -> term
                    let n = index.DocumentFrequency[term]
                    add (prefix + shown + " ") shown (if n = 1 then "1 mod" else $"{n} mods") SuggestionKind.Term

                for d in titles do
                    add ("\"" + d.Title.Replace("\"", "") + "\"") d.Title (ModCategory.displayName d.Category) SuggestionKind.Title

            // Earlier queries that begin the same way.
            for h in history do
                if results.Count < limit + 2
                   && h.StartsWith(input.TrimStart(), StringComparison.OrdinalIgnoreCase)
                   && not (String.Equals(h, input, StringComparison.OrdinalIgnoreCase)) then
                    add h h "" SuggestionKind.History

        results |> Seq.truncate limit |> Seq.toArray
