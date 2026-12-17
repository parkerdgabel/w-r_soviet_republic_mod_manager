namespace Wrsr.ModManager.Core.Search

open System
open System.Collections.Generic
open System.Diagnostics
open Wrsr.ModManager.Core

/// One search result.
type SearchHit =
    { /// The matching mod.
      Doc: SearchDoc
      /// Relevance score; only comparable within one result set.
      Score: float }

/// One selectable value of a facet, with the number of results it would give.
type FacetValue =
    { /// The value as written in a query (<c>building-skin</c>).
      Value: string
      /// The value as shown to users (<c>Building skin</c>).
      Label: string
      /// Number of results that have this value.
      Count: int
      /// True when the current query already filters on this value.
      Selected: bool }

/// A group of filter values for one query field.
type Facet =
    { /// Query field the values belong to (<c>type</c>, <c>tag</c>, …).
      Field: string
      /// Heading shown above the values.
      Title: string
      /// The values, most useful first.
      Values: FacetValue[] }

/// The outcome of a search.
type SearchResults =
    { /// The query that was run.
      Query: SearchQuery
      /// The requested page of results.
      Hits: SearchHit[]
      /// Total number of matching mods across all pages.
      Total: int
      /// Index of the first hit within the full result list.
      Offset: int
      /// Filter values with result counts.
      Facets: Facet[]
      /// Folded words that matched, including completed prefixes and corrected typos; used for highlighting.
      HighlightTerms: string[]
      /// The query with typos corrected, when corrections were applied to find results; otherwise empty.
      CorrectedQuery: string
      /// How long the search took.
      ElapsedMilliseconds: float }

[<Struct>]
type internal Posting = { Doc: int; Field: int; Tf: int }

/// An in-memory full-text index over a set of mods.
///
/// The index is immutable: build a new one when the set of mods changes. Building and
/// searching a few tens of thousands of mods takes milliseconds, so no persistence is needed.
[<Sealed>]
type SearchIndex(documents: seq<SearchDoc>) =

    // Field numbers and their weights: a hit in the title counts for more than one in the description.
    static let fieldTitle = 0
    static let fieldTags = 1
    static let fieldAuthor = 2
    static let fieldDescription = 3
    static let fieldId = 4
    static let fieldCount = 5
    static let fieldWeights = [| 4.0; 2.5; 2.0; 1.0; 6.0 |]
    static let k1 = 1.2
    static let b = 0.6

    // Facet kinds; each owns one bit of a per-document "failed filters" mask.
    static let facetFields = [| "type"; "tag"; "origin"; "is"; "author"; "dlc" |]
    static let otherBit = 1 <<< 7

    let docs = if isNull (box documents) then [||] else Array.ofSeq documents

    let fieldTokens: string[][][] =
        docs
        |> Array.map (fun d ->
            [| Text.tokenize d.Title
               d.Tags |> Array.collect Text.tokenize
               Text.tokenize d.Author
               Text.tokenize d.Description
               [| d.Id.ToString(Globalization.CultureInfo.InvariantCulture) |] |])

    let foldedTitles = fieldTokens |> Array.map (fun f -> String.Join(" ", f[fieldTitle]))
    let foldedTags = docs |> Array.map (fun d -> d.Tags |> Array.map Text.fold)
    let foldedAuthors = docs |> Array.map (fun d -> Text.fold d.Author)
    let foldedDlc = docs |> Array.map (fun d -> d.RequiredDlc |> Array.map Text.fold)

    let averageLength =
        Array.init fieldCount (fun f ->
            if docs.Length = 0 then
                1.0
            else
                max 1.0 (fieldTokens |> Array.averageBy (fun t -> float t[f].Length)))

    let postings = Dictionary<string, ResizeArray<Posting>>(StringComparer.Ordinal)
    let documentFrequency = Dictionary<string, int>(StringComparer.Ordinal)
    let surfaceForms = Dictionary<string, string>(StringComparer.Ordinal)

    do
        for d in 0 .. docs.Length - 1 do
            let seen = HashSet<string>(StringComparer.Ordinal)

            for f in 0 .. fieldCount - 1 do
                for KeyValue(token, tf) in fieldTokens[d][f] |> Array.countBy id |> dict do
                    let list =
                        match postings.TryGetValue token with
                        | true, l -> l
                        | _ ->
                            let l = ResizeArray<Posting>()
                            postings[token] <- l
                            l

                    list.Add { Doc = d; Field = f; Tf = tf }
                    seen.Add token |> ignore

            for token in seen do
                documentFrequency[token] <- (match documentFrequency.TryGetValue token with | true, n -> n + 1 | _ -> 1)

            // Remember how words were actually written, so suggestions can show "ЗИЛ" rather than "zil".
            for source in Seq.append [ docs[d].Title ] docs[d].Tags do
                for span in Text.tokenizeWithSpans source do
                    if not (surfaceForms.ContainsKey span.Token) then
                        surfaceForms[span.Token] <- source.Substring(span.Start, span.Length)

    let vocabulary =
        let keys = Array.ofSeq postings.Keys
        Array.Sort(keys, StringComparer.Ordinal)
        keys

    let allowedFields (field: TextField) : int[] =
        match field with
        | TextField.Title -> [| fieldTitle |]
        | TextField.Author -> [| fieldAuthor |]
        | TextField.Description -> [| fieldDescription |]
        | TextField.Tag -> [| fieldTags |]
        | _ -> [| fieldTitle; fieldTags; fieldAuthor; fieldDescription; fieldId |]

    let idf (token: string) =
        let df = match documentFrequency.TryGetValue token with | true, n -> float n | _ -> 0.0
        Math.Log(1.0 + (float docs.Length - df + 0.5) / (df + 0.5))

    /// Index of the first vocabulary word that is not ordered before the given text.
    let lowerBound (text: string) =
        let mutable lo = 0
        let mutable hi = vocabulary.Length

        while lo < hi do
            let mid = (lo + hi) / 2

            if String.CompareOrdinal(vocabulary[mid], text) < 0 then lo <- mid + 1 else hi <- mid

        lo

    let prefixMatches (token: string) (limit: int) : string[] =
        let result = ResizeArray<string>()
        let mutable i = lowerBound token

        while i < vocabulary.Length && result.Count < limit && vocabulary[i].StartsWith(token, StringComparison.Ordinal) do
            result.Add vocabulary[i]
            i <- i + 1

        result.ToArray()

    /// The words a query token may stand for, each with a weight: the word itself, longer words
    /// it is a prefix of, and - only when neither exists - words within a typo or two.
    let expand (token: string) : (string * float)[] * bool =
        let exactAndPrefix =
            prefixMatches token 200
            |> Array.filter (fun term -> term.Length = token.Length || token.Length >= 2)
            |> Array.map (fun term ->
                if term.Length = token.Length then
                    term, 1.0
                else
                    term, 0.55 + 0.3 * float token.Length / float term.Length)

        if exactAndPrefix.Length > 0 then
            exactAndPrefix, false
        else
            let allowed = Text.allowedTypos token.Length

            if allowed = 0 then
                [||], false
            else
                let candidates =
                    vocabulary
                    |> Array.choose (fun term ->
                        if abs (term.Length - token.Length) > allowed then
                            None
                        else
                            let d = Text.editDistance token term allowed
                            if d <= allowed then Some(term, d) else None)
                    |> Array.sortBy (fun (term, d) -> d, -documentFrequency[term])
                    |> Array.truncate 20

                candidates |> Array.map (fun (term, d) -> term, (if d <= 1 then 0.45 else 0.25)), candidates.Length > 0

    /// Scores every document containing one of the expansions, keeping the best expansion per document.
    let scoreExpansions (expansions: (string * float)[]) (fields: int[]) : Dictionary<int, float> =
        let best = Dictionary<int, float>()

        for (term, weight) in expansions do
            let perDoc = Dictionary<int, float>()
            let termIdf = idf term

            for p in postings[term] do
                if Array.contains p.Field fields then
                    let length = float (fieldTokens[p.Doc][p.Field]).Length
                    let norm = float p.Tf / (float p.Tf + k1 * (1.0 - b + b * length / averageLength[p.Field]))
                    let contribution = weight * termIdf * fieldWeights[p.Field] * norm
                    perDoc[p.Doc] <- (match perDoc.TryGetValue p.Doc with | true, s -> s + contribution | _ -> contribution)

            for KeyValue(doc, score) in perDoc do
                match best.TryGetValue doc with
                | true, existing when existing >= score -> ()
                | _ -> best[doc] <- score

        best

    let containsSequence (tokens: string[]) (phrase: string[]) =
        let mutable found = false
        let mutable i = 0

        while not found && i + phrase.Length <= tokens.Length do
            let mutable same = true
            let mutable k = 0

            while same && k < phrase.Length do
                if not (String.Equals(tokens[i + k], phrase[k], StringComparison.Ordinal)) then
                    same <- false

                k <- k + 1

            found <- same
            i <- i + 1

        found

    /// Scores documents that contain the phrase's words next to each other in one field.
    let scorePhrase (phrase: string[]) (fields: int[]) : Dictionary<int, float> =
        let result = Dictionary<int, float>()

        if phrase |> Array.forall postings.ContainsKey then
            let perToken = phrase |> Array.map (fun t -> scoreExpansions [| t, 1.0 |] fields)

            for KeyValue(doc, _) in perToken[0] do
                if perToken |> Array.forall (fun s -> s.ContainsKey doc)
                   && fields |> Array.exists (fun f -> containsSequence (fieldTokens[doc][f]) phrase) then
                    result[doc] <- 1.5 * (perToken |> Array.sumBy (fun s -> s[doc]))

        result

    let facetKind (field: string) = Array.IndexOf(facetFields, field)

    let stateOf (flag: StateFlag) (d: SearchDoc) =
        match flag with
        | StateFlag.Installed -> d.Installed
        | StateFlag.Enabled -> d.Installed && d.Enabled
        | StateFlag.Disabled -> d.Installed && not d.Enabled
        | StateFlag.Outdated -> d.Outdated
        | StateFlag.MissingDependencies -> d.MissingDependencies
        | StateFlag.Plugin -> d.HasPlugin
        | StateFlag.Problem -> d.HasProblems
        | _ -> false

    let passes (clause: FilterClause) (i: int) : bool =
        let d = docs[i]

        let holds =
            match clause.Filter with
            | QueryFilter.Category categories -> Array.contains d.Category categories
            | QueryFilter.Tag tags ->
                tags |> Array.exists (fun wanted -> foldedTags[i] |> Array.exists (fun tag -> tag = wanted || tag.Contains wanted))
            | QueryFilter.Author authors -> authors |> Array.exists (fun a -> a <> "" && foldedAuthors[i].Contains a)
            | QueryFilter.Dlc names -> names |> Array.exists (fun n -> foldedDlc[i] |> Array.exists (fun dlc -> dlc.Contains n))
            | QueryFilter.Origin origins -> d.Installed && Array.contains d.Origin origins
            | QueryFilter.State flag -> stateOf flag d
            | QueryFilter.Size(low, high) -> d.SizeBytes >= low && d.SizeBytes <= high
            | QueryFilter.Updated(from, until) -> d.UpdatedUtc >= from && d.UpdatedUtc < until
            | QueryFilter.Subscribers(low, high) -> d.Subscriptions >= low && d.Subscriptions <= high
            | QueryFilter.Id ids -> Array.contains d.Id ids

        holds <> clause.Negated

    let isSelected (clauses: FilterClause[]) (field: string) (test: QueryFilter -> bool) =
        clauses |> Array.exists (fun c -> not c.Negated && c.Field = field && test c.Filter)

    let top (count: int) (selected: string -> bool) (counts: seq<string * string * int>) =
        // Keep the most frequent values, plus any that are selected so they can be switched off.
        let ordered = counts |> Seq.sortBy (fun (_, label, n) -> -n, label) |> Seq.toArray
        let head = ordered |> Array.truncate count
        let extra = ordered |> Array.skip head.Length |> Array.filter (fun (value, _, _) -> selected value)
        Array.append head extra

    /// Runs a query. With <c>keepOrder</c> the text terms and sorting are ignored and documents
    /// keep the order they were indexed in - used for results already ranked by Steam.
    let run (query: SearchQuery) (offset: int) (limit: int) (keepOrder: bool) : SearchResults =
        let watch = Stopwatch.StartNew()
        let highlight = HashSet<string>(StringComparer.Ordinal)
        let corrections = ResizeArray<QueryTerm * string>()

        // 1. Text: every positive term must match; negated terms remove documents.
        let mutable scores: Dictionary<int, float> = null
        let excluded = HashSet<int>()
        let mutable hasText = false

        if keepOrder then
            for term in query.Terms do
                if not term.Negated then
                    term.Tokens |> Array.iter (highlight.Add >> ignore)

        // Exclusions still apply to pre-ranked results; only positive matching is left to the remote service.
        for term in (if keepOrder then query.Terms |> Array.filter (fun t -> t.Negated) else query.Terms) do
            let fields = allowedFields term.Field

            let matched =
                if term.IsPhrase then
                    if not term.Negated then
                        term.Tokens |> Array.iter (highlight.Add >> ignore)

                    scorePhrase term.Tokens fields
                else
                    let expansions, fuzzy = expand term.Tokens[0]

                    if not term.Negated then
                        highlight.Add term.Tokens[0] |> ignore
                        expansions |> Array.truncate 50 |> Array.iter (fst >> highlight.Add >> ignore)

                        if fuzzy && term.RawLength > 0 then
                            corrections.Add(term, fst expansions[0])

                    // Typo tolerance never applies to exclusions: "-skin" must not remove "skins" look-alikes.
                    scoreExpansions (if term.Negated && fuzzy then [||] else expansions) fields

            if term.Negated then
                excluded.UnionWith matched.Keys
            else
                hasText <- true

                if isNull scores then
                    scores <- matched
                else
                    let merged = Dictionary<int, float>()

                    for KeyValue(doc, score) in scores do
                        match matched.TryGetValue doc with
                        | true, other -> merged[doc] <- score + other
                        | _ -> ()

                    scores <- merged

        let candidates =
            if isNull scores then
                [| for i in 0 .. docs.Length - 1 do
                       if not (excluded.Contains i) then
                           yield i, 0.0 |]
            else
                [| for KeyValue(doc, score) in scores do
                       if not (excluded.Contains doc) then
                           yield doc, score |]

        // 2. Filters: record which facet groups each candidate fails, so that each facet can be
        //    counted as if its own filter were not applied (letting users switch between values).
        let masks =
            candidates
            |> Array.map (fun (doc, _) ->
                let mutable mask = 0

                for clause in query.Filters do
                    if not (passes clause doc) then
                        let kind = facetKind clause.Field
                        mask <- mask ||| (if kind >= 0 && not clause.Negated then 1 <<< kind else otherBit)

                mask)

        let queryText =
            query.Terms |> Array.filter (fun t -> not t.Negated) |> Array.collect (fun t -> t.Tokens) |> String.concat " "

        let hits =
            [| for n in 0 .. candidates.Length - 1 do
                   if masks[n] = 0 then
                       let doc, score = candidates[n]
                       let d = docs[doc]

                       let boosted =
                           if not hasText then
                               0.0
                           else
                               let titleBoost =
                                   if foldedTitles[doc] = queryText then 2.0
                                   elif foldedTitles[doc].StartsWith(queryText, StringComparison.Ordinal) then 1.4
                                   else 1.0

                               score * titleBoost * (1.0 + 0.04 * Math.Log10(1.0 + float (max d.Subscriptions 0L)))

                       yield { Doc = d; Score = boosted } |]

        // 3. Order.
        let byTitle (a: SearchHit) (b: SearchHit) =
            String.Compare(a.Doc.Title, b.Doc.Title, StringComparison.OrdinalIgnoreCase)

        let direction = if query.SortDescending then -1 else 1

        let comparison (a: SearchHit) (b: SearchHit) : int =
            let primary =
                match query.Sort with
                | SortKey.Updated -> direction * compare a.Doc.UpdatedUtc b.Doc.UpdatedUtc
                | SortKey.Created -> direction * compare a.Doc.CreatedUtc b.Doc.CreatedUtc
                | SortKey.Subscriptions -> direction * compare a.Doc.Subscriptions b.Doc.Subscriptions
                | SortKey.Rating -> direction * compare a.Doc.Score b.Doc.Score
                | SortKey.Size -> direction * compare a.Doc.SizeBytes b.Doc.SizeBytes
                | SortKey.Name -> direction * byTitle a b
                | _ ->
                    if hasText then
                        match compare b.Score a.Score with
                        | 0 -> compare b.Doc.Subscriptions a.Doc.Subscriptions
                        | c -> c
                    else
                        match compare b.Doc.Subscriptions a.Doc.Subscriptions with
                        | 0 -> compare b.Doc.UpdatedUtc a.Doc.UpdatedUtc
                        | c -> c

            match primary with
            | 0 ->
                match byTitle a b with
                | 0 -> compare a.Doc.Id b.Doc.Id
                | c -> c
            | c -> c

        let sorted = if keepOrder then hits else Array.sortWith comparison hits
        let offset = max 0 offset
        let page = sorted |> Array.skip (min offset sorted.Length) |> Array.truncate (max 0 limit)

        // 4. Facets.
        let counted (kind: int) =
            let bit = 1 <<< kind

            seq {
                for n in 0 .. candidates.Length - 1 do
                    if masks[n] &&& ~~~bit = 0 then
                        yield fst candidates[n]
            }

        let facets = ResizeArray<Facet>()

        let addFacet (field: string) (title: string) (values: FacetValue[]) =
            if values.Length > 0 then
                facets.Add
                    { Field = field
                      Title = title
                      Values = values }

        // Type
        let typeSelected (c: ModCategory) =
            isSelected query.Filters "type" (function QueryFilter.Category cs -> Array.contains c cs | _ -> false)

        let typeCounts = counted 0 |> Seq.countBy (fun i -> docs[i].Category) |> dict

        addFacet
            "type"
            "Type"
            [| for c in ModCategory.all do
                   let count = match typeCounts.TryGetValue c with | true, n -> n | _ -> 0

                   if count > 0 || typeSelected c then
                       yield
                           { Value = ModCategory.slug c
                             Label = ModCategory.displayName c
                             Count = count
                             Selected = typeSelected c } |]

        // Tags (the category tag itself is already covered by Type)
        let tagSelected (folded: string) =
            isSelected query.Filters "tag" (function QueryFilter.Tag ts -> Array.contains folded ts | _ -> false)

        let tagCounts =
            counted 1
            |> Seq.collect (fun i -> docs[i].Tags |> Seq.filter (fun t -> ModCategory.ofSteamTag t = ModCategory.Unknown) |> Seq.distinct)
            |> Seq.countBy id
            |> Seq.map (fun (tag, n) -> tag, tag, n)

        addFacet
            "tag"
            "Tags"
            [| for (tag, _, n) in top 14 (fun t -> tagSelected (Text.fold t)) tagCounts ->
                   { Value = tag
                     Label = tag
                     Count = n
                     Selected = tagSelected (Text.fold tag) } |]

        // Origin (installed mods only)
        let originSelected (o: ModOrigin) =
            isSelected query.Filters "origin" (function QueryFilter.Origin os -> Array.contains o os | _ -> false)

        let originCounts = counted 2 |> Seq.filter (fun i -> docs[i].Installed) |> Seq.countBy (fun i -> docs[i].Origin)

        addFacet
            "origin"
            "Source"
            [| for (origin, n) in originCounts |> Seq.sortBy fst ->
                   { Value = SearchDoc.originSlug origin
                     Label = SearchDoc.originDisplayName origin
                     Count = n
                     Selected = originSelected origin } |]

        // State
        let stateSelected (flag: StateFlag) =
            isSelected query.Filters "is" (function QueryFilter.State f -> f = flag | _ -> false)

        let stateDocs = counted 3 |> Seq.toArray

        let states =
            [| StateFlag.Installed, "installed", "Installed"
               StateFlag.Enabled, "enabled", "Enabled"
               StateFlag.Disabled, "disabled", "Disabled"
               StateFlag.Outdated, "outdated", "Update available"
               StateFlag.MissingDependencies, "missing-deps", "Missing dependencies"
               StateFlag.Plugin, "plugin", "Contains DLL plugin"
               StateFlag.Problem, "problem", "Has problems" |]

        addFacet
            "is"
            "Status"
            [| for (flag, value, label) in states do
                   let count = stateDocs |> Array.sumBy (fun i -> if stateOf flag docs[i] then 1 else 0)

                   if count > 0 || stateSelected flag then
                       yield
                           { Value = value
                             Label = label
                             Count = count
                             Selected = stateSelected flag } |]

        // Authors
        let authorSelected (folded: string) =
            isSelected query.Filters "author" (function QueryFilter.Author xs -> Array.contains folded xs | _ -> false)

        let authorCounts =
            counted 4
            |> Seq.filter (fun i -> docs[i].Author <> "")
            |> Seq.countBy (fun i -> docs[i].Author)
            |> Seq.map (fun (a, n) -> a, a, n)

        addFacet
            "author"
            "Author"
            [| for (author, _, n) in top 8 (fun a -> authorSelected (Text.fold a)) authorCounts ->
                   { Value = author
                     Label = author
                     Count = n
                     Selected = authorSelected (Text.fold author) } |]

        // Required DLC
        let dlcSelected (folded: string) =
            isSelected query.Filters "dlc" (function QueryFilter.Dlc xs -> Array.contains folded xs | _ -> false)

        let dlcCounts =
            counted 5 |> Seq.collect (fun i -> Seq.distinct docs[i].RequiredDlc) |> Seq.countBy id |> Seq.map (fun (d, n) -> d, d, n)

        addFacet
            "dlc"
            "Required DLC"
            [| for (dlc, _, n) in top 10 (fun d -> dlcSelected (Text.fold d)) dlcCounts ->
                   { Value = dlc
                     Label = dlc
                     Count = n
                     Selected = dlcSelected (Text.fold dlc) } |]

        // 5. "Showing results for …" when typos were corrected.
        let corrected =
            if corrections.Count = 0 || hits.Length = 0 then
                ""
            else
                let mutable text = query.Raw

                for (term, replacement) in corrections |> Seq.sortByDescending (fun (t, _) -> t.RawStart) do
                    let shown = match surfaceForms.TryGetValue replacement with | true, s -> s.ToLowerInvariant() | _ -> replacement
                    text <- text.Substring(0, term.RawStart) + shown + text.Substring(term.RawStart + term.RawLength)

                text

        watch.Stop()

        { Query = query
          Hits = page
          Total = sorted.Length
          Offset = offset
          Facets = facets.ToArray()
          HighlightTerms = Array.ofSeq highlight
          CorrectedQuery = corrected
          ElapsedMilliseconds = watch.Elapsed.TotalMilliseconds }

    /// An index over no mods.
    static member Empty = SearchIndex(Seq.empty)

    /// Number of mods in the index.
    member _.Count = docs.Length

    /// The indexed mods.
    member _.Documents: IReadOnlyList<SearchDoc> = docs

    member internal _.Vocabulary = vocabulary
    member internal _.DocumentFrequency = documentFrequency
    member internal _.SurfaceForms = surfaceForms
    member internal _.PrefixMatches(token: string, limit: int) = prefixMatches token limit

    /// Looks a mod up by id.
    member _.TryFind(id: uint64, [<Runtime.InteropServices.Out>] doc: byref<SearchDoc>) : bool =
        match docs |> Array.tryFind (fun d -> d.Id = id) with
        | Some d ->
            doc <- d
            true
        | None -> false

    /// Runs a query and returns one page of results together with facet counts.
    member _.Search(query: SearchQuery, offset: int, limit: int) : SearchResults = run query offset limit false

    /// Applies only the query's filters, keeping the documents in the order they were indexed.
    /// Use this for a page of results that an external service (the Steam Workshop) has already
    /// matched and ranked: its order is preserved while filters, facets and highlighting still work.
    member _.FilterInOrder(query: SearchQuery) : SearchResults = run query 0 Int32.MaxValue true

    /// Parses and runs a query in one step.
    member this.Search(raw: string, now: DateTimeOffset, offset: int, limit: int) : SearchResults =
        this.Search(Query.parse raw now, offset, limit)
