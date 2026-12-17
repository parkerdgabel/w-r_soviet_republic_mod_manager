namespace Wrsr.ModManager.Core.Search

open System
open System.Globalization
open Wrsr.ModManager.Core

/// How results are ordered.
type SortKey =
    /// Best text match first (most subscribed first when there is no text).
    | Relevance = 0
    /// Most recently updated first.
    | Updated = 1
    /// Most recently published first.
    | Created = 2
    /// Most subscribed first.
    | Subscriptions = 3
    /// Best rated first.
    | Rating = 4
    /// Largest first.
    | Size = 5
    /// Alphabetical by title.
    | Name = 6

/// Which part of a mod a search word must appear in.
type TextField =
    /// Anywhere: title, tags, author or description.
    | Any = 0
    /// Title only (<c>title:</c>).
    | Title = 1
    /// Author only.
    | Author = 2
    /// Description only (<c>desc:</c>).
    | Description = 3
    /// Tags only.
    | Tag = 4

/// A yes/no property a mod can be filtered on with <c>is:</c>.
type StateFlag =
    /// Present on disk.
    | Installed = 0
    /// Will be loaded by the game.
    | Enabled = 1
    /// Installed but not deployed.
    | Disabled = 2
    /// A newer version exists on the Workshop.
    | Outdated = 3
    /// Requires items that are not installed and enabled.
    | MissingDependencies = 4
    /// Ships DLL plugins.
    | Plugin = 5
    /// The scan found problems with the mod's files.
    | Problem = 6

/// A word or phrase to look for.
type QueryTerm =
    { /// Folded words; more than one only for quoted phrases.
      Tokens: string[]
      /// True for a quoted phrase whose words must be adjacent.
      IsPhrase: bool
      /// True when prefixed with <c>-</c>: matching mods are excluded.
      Negated: bool
      /// Where the term must appear.
      Field: TextField
      /// Offset of the word in the raw query (used to offer corrections).
      RawStart: int
      /// Length of the word in the raw query.
      RawLength: int }

/// A structured restriction such as <c>type:vehicle</c> or <c>size:&gt;50mb</c>.
[<RequireQualifiedAccess>]
type QueryFilter =
    /// Any of the listed categories.
    | Category of ModCategory[]
    /// Any of the listed tags (folded).
    | Tag of string[]
    /// Any of the listed authors (folded, matched as a substring).
    | Author of string[]
    /// Any of the listed DLC names (folded, matched as a substring).
    | Dlc of string[]
    /// Any of the listed origins.
    | Origin of ModOrigin[]
    /// A yes/no property.
    | State of StateFlag
    /// Size in bytes within the inclusive range.
    | Size of Min: int64 * Max: int64
    /// Updated at or after <c>From</c> and before <c>Until</c>.
    | Updated of From: DateTimeOffset * Until: DateTimeOffset
    /// Subscriber count within the inclusive range.
    | Subscribers of Min: int64 * Max: int64
    /// One of the listed item ids.
    | Id of uint64[]

/// A filter together with whether it is negated.
type FilterClause =
    { /// The restriction.
      Filter: QueryFilter
      /// True when prefixed with <c>-</c>.
      Negated: bool
      /// The field name as typed, normalised (<c>type</c>, <c>tag</c>, …).
      Field: string }

/// A parsed search query.
type SearchQuery =
    { /// The text exactly as typed.
      Raw: string
      /// Words and phrases to match.
      Terms: QueryTerm[]
      /// Structured filters; all must hold.
      Filters: FilterClause[]
      /// Requested ordering.
      Sort: SortKey
      /// True for descending order.
      SortDescending: bool
      /// True when the query itself contains <c>sort:</c>.
      HasExplicitSort: bool
      /// Parts of the query that could not be understood, phrased for the user.
      Warnings: string[] }

/// Parser for the search query language.
///
/// <code>
/// tram depot                 both words, anywhere
/// "tram depot"               the exact phrase
/// -skin                      exclude a word
/// type:vehicle tag:bus       structured filters (comma = or: type:building,vehicle)
/// author:"Some One"          quoted values
/// is:enabled -is:outdated    state filters
/// size:&gt;50mb updated:&gt;=2026-01 subs:&gt;1000 updated:30d
/// title:zil desc:refinery    restrict a word to one field
/// sort:updated  sort:name-desc
/// </code>
[<RequireQualifiedAccess>]
module Query =

    [<Struct>]
    type private Word =
        { Text: string
          Start: int
          Length: int }

    /// Splits on whitespace, keeping quoted sections (which may contain spaces) inside one word.
    let private words (raw: string) : Word[] =
        let result = ResizeArray<Word>()
        let mutable i = 0

        while i < raw.Length do
            if Char.IsWhiteSpace raw[i] then
                i <- i + 1
            else
                let start = i
                let mutable inQuote = false

                while i < raw.Length && (inQuote || not (Char.IsWhiteSpace raw[i])) do
                    if raw[i] = '"' then
                        inQuote <- not inQuote

                    i <- i + 1

                result.Add
                    { Text = raw.Substring(start, i - start)
                      Start = start
                      Length = i - start }

        result.ToArray()

    let private fieldAliases =
        dict
            [ "type", "type"; "category", "type"; "cat", "type"; "kind", "type"
              "tag", "tag"; "tags", "tag"
              "author", "author"; "by", "author"; "creator", "author"
              "dlc", "dlc"
              "origin", "origin"; "source", "origin"; "from", "origin"
              "is", "is"; "has", "is"
              "size", "size"
              "updated", "updated"; "date", "updated"
              "subs", "subs"; "subscribers", "subs"; "subscriptions", "subs"
              "sort", "sort"; "order", "sort"
              "title", "title"; "name", "title"
              "desc", "desc"; "description", "desc"
              "id", "id" ]

    /// The canonical field names of the query language, for help and autocomplete.
    [<CompiledName("Fields")>]
    let fields: string[] =
        [| "type"; "tag"; "author"; "is"; "origin"; "dlc"; "size"; "updated"; "subs"; "title"; "desc"; "id"; "sort" |]

    /// Values accepted by <c>is:</c>.
    [<CompiledName("StateValues")>]
    let stateValues: string[] =
        [| "installed"; "enabled"; "disabled"; "outdated"; "missing-deps"; "plugin"; "problem" |]

    /// Values accepted by <c>origin:</c>.
    [<CompiledName("OriginValues")>]
    let originValues: string[] = [| "steam"; "managed"; "local"; "pack" |]

    /// Values accepted by <c>sort:</c>.
    [<CompiledName("SortValues")>]
    let sortValues: string[] =
        [| "relevance"; "updated"; "created"; "subs"; "rating"; "size"; "name" |]

    /// Resolves a field name or alias (<c>category</c> → <c>type</c>); empty when unknown.
    [<CompiledName("CanonicalField")>]
    let canonicalField (name: string) : string =
        match fieldAliases.TryGetValue((if isNull name then "" else name).ToLowerInvariant()) with
        | true, f -> f
        | _ -> ""

    let private unquote (s: string) = s.Replace("\"", "")

    /// Splits a comma-separated value list, honouring quotes.
    let private splitValues (value: string) : string[] =
        let parts = ResizeArray<string>()
        let sb = Text.StringBuilder()
        let mutable inQuote = false

        for ch in value do
            if ch = '"' then
                inQuote <- not inQuote
            elif ch = ',' && not inQuote then
                parts.Add(sb.ToString())
                sb.Clear() |> ignore
            else
                sb.Append ch |> ignore

        parts.Add(sb.ToString())
        parts |> Seq.map (fun p -> p.Trim()) |> Seq.filter (fun p -> p <> "") |> Seq.toArray

    let private parseState (value: string) =
        match value.ToLowerInvariant() with
        | "installed" | "local" -> Some StateFlag.Installed
        | "enabled" | "active" | "on" -> Some StateFlag.Enabled
        | "disabled" | "inactive" | "off" -> Some StateFlag.Disabled
        | "outdated" | "update" | "updatable" -> Some StateFlag.Outdated
        | "missing-deps" | "missingdeps" | "missing" | "broken-deps" -> Some StateFlag.MissingDependencies
        | "plugin" | "dll" -> Some StateFlag.Plugin
        | "problem" | "problems" | "broken" | "invalid" -> Some StateFlag.Problem
        | _ -> None

    let private parseOrigin (value: string) =
        match value.ToLowerInvariant() with
        | "steam" | "subscribed" | "workshop" -> Some ModOrigin.SteamSubscribed
        | "managed" | "library" | "manager" -> Some ModOrigin.Managed
        | "local" | "wip" | "manual" -> Some ModOrigin.LocalWip
        | "pack" | "loose" -> Some ModOrigin.LoosePack
        | _ -> None

    /// Splits a leading comparison operator from a value: <c>&gt;=50mb</c> → (<c>&gt;=</c>, <c>50mb</c>).
    let private splitOperator (value: string) =
        if value.StartsWith ">=" then ">=", value.Substring 2
        elif value.StartsWith "<=" then "<=", value.Substring 2
        elif value.StartsWith ">" then ">", value.Substring 1
        elif value.StartsWith "<" then "<", value.Substring 1
        elif value.StartsWith "=" then "=", value.Substring 1
        else "", value

    let private parseNumber (text: string) (units: (string * float) list) : int64 option =
        let lower = text.Trim().ToLowerInvariant()

        let multiplier, digits =
            units
            |> List.tryFind (fun (suffix, _) -> lower.EndsWith suffix)
            |> Option.map (fun (suffix, m) -> m, lower.Substring(0, lower.Length - suffix.Length))
            |> Option.defaultValue (1.0, lower)

        match Double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture) with
        | true, v when v >= 0.0 -> Some(int64 (v * multiplier))
        | _ -> None

    let private sizeUnits =
        [ "kb", 1024.0; "mb", 1048576.0; "gb", 1073741824.0; "k", 1024.0; "m", 1048576.0; "g", 1073741824.0; "b", 1.0 ]

    let private countUnits = [ "k", 1000.0; "m", 1000000.0 ]

    let private range (op: string) (value: int64) : int64 * int64 =
        match op with
        | ">" -> value + 1L, Int64.MaxValue
        | ">=" -> value, Int64.MaxValue
        | "<" -> 0L, value - 1L
        | "<=" -> 0L, value
        | _ -> value, value

    /// Parses a calendar period (<c>2026</c>, <c>2026-01</c>, <c>2026-01-15</c>) into its start and end.
    let private parsePeriod (text: string) : (DateTimeOffset * DateTimeOffset) option =
        let parts = text.Split('-')

        let num (s: string) =
            match Int32.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, v -> Some v
            | _ -> None

        try
            match parts |> Array.map num with
            | [| Some y |] when y >= 1990 && y <= 9000 ->
                let from = DateTimeOffset(y, 1, 1, 0, 0, 0, TimeSpan.Zero)
                Some(from, from.AddYears 1)
            | [| Some y; Some m |] ->
                let from = DateTimeOffset(y, m, 1, 0, 0, 0, TimeSpan.Zero)
                Some(from, from.AddMonths 1)
            | [| Some y; Some m; Some d |] ->
                let from = DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero)
                Some(from, from.AddDays 1.0)
            | _ -> None
        with :? ArgumentOutOfRangeException ->
            None

    /// Parses a relative age (<c>30d</c>, <c>2w</c>, <c>6m</c>, <c>1y</c>) into the moment that long ago.
    let private parseAge (text: string) (now: DateTimeOffset) : DateTimeOffset option =
        let lower = text.ToLowerInvariant()

        if lower.Length < 2 then
            None
        else
            match Int32.TryParse(lower.Substring(0, lower.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture) with
            | true, n ->
                match lower[lower.Length - 1] with
                | 'd' -> Some(now.AddDays(-(float n)))
                | 'w' -> Some(now.AddDays(-(float n) * 7.0))
                | 'm' -> Some(now.AddMonths(-n))
                | 'y' -> Some(now.AddYears(-n))
                | _ -> None
            | _ -> None

    let private parseUpdated (value: string) (now: DateTimeOffset) : QueryFilter option =
        let op, rest = splitOperator value

        match parsePeriod rest with
        | Some(from, until) ->
            match op with
            | ">" -> Some(QueryFilter.Updated(until, DateTimeOffset.MaxValue))
            | ">=" -> Some(QueryFilter.Updated(from, DateTimeOffset.MaxValue))
            | "<" -> Some(QueryFilter.Updated(DateTimeOffset.MinValue, from))
            | "<=" -> Some(QueryFilter.Updated(DateTimeOffset.MinValue, until))
            | _ -> Some(QueryFilter.Updated(from, until))
        | None ->
            match parseAge rest now with
            | Some moment ->
                match op with
                // "older than 30 days"
                | ">" | ">=" -> Some(QueryFilter.Updated(DateTimeOffset.MinValue, moment))
                // "within the last 30 days" (also the meaning with no operator)
                | _ -> Some(QueryFilter.Updated(moment, DateTimeOffset.MaxValue))
            | None -> None

    let private parseSort (value: string) : (SortKey * bool) option =
        let lower = value.ToLowerInvariant()

        let name, direction =
            if lower.EndsWith "-asc" then lower.Substring(0, lower.Length - 4), Some false
            elif lower.EndsWith "-desc" then lower.Substring(0, lower.Length - 5), Some true
            else lower, None

        let key =
            match name with
            | "relevance" | "best" | "match" -> Some SortKey.Relevance
            | "updated" | "recent" | "date" -> Some SortKey.Updated
            | "created" | "new" | "newest" | "published" -> Some SortKey.Created
            | "subs" | "subscribers" | "subscriptions" | "popular" | "popularity" -> Some SortKey.Subscriptions
            | "rating" | "score" | "rated" -> Some SortKey.Rating
            | "size" -> Some SortKey.Size
            | "name" | "title" | "alpha" -> Some SortKey.Name
            | _ -> None

        // Names read naturally A→Z; everything else reads best biggest/newest first.
        key |> Option.map (fun k -> k, defaultArg direction (k <> SortKey.Name))

    /// Parses a query. <paramref name="now"/> anchors relative dates such as <c>updated:30d</c>.
    /// Parsing never fails: anything not understood is searched as plain text and reported in <c>Warnings</c>.
    [<CompiledName("Parse")>]
    let parse (raw: string) (now: DateTimeOffset) : SearchQuery =
        let raw = if isNull raw then "" else raw
        let terms = ResizeArray<QueryTerm>()
        let filters = ResizeArray<FilterClause>()
        let warnings = ResizeArray<string>()
        let mutable sort = SortKey.Relevance
        let mutable descending = true
        let mutable explicitSort = false

        let addText (text: string) (negated: bool) (field: TextField) (start: int) (length: int) =
            let quoted = text.Contains '"'
            let tokens = Text.tokenize (unquote text)

            if tokens.Length > 0 then
                if quoted && tokens.Length > 1 then
                    terms.Add
                        { Tokens = tokens
                          IsPhrase = true
                          Negated = negated
                          Field = field
                          RawStart = start
                          RawLength = length }
                else
                    // An unquoted word like "t-34" yields two tokens that must both match.
                    for token in tokens do
                        terms.Add
                            { Tokens = [| token |]
                              IsPhrase = false
                              Negated = negated
                              Field = field
                              RawStart = start
                              RawLength = (if tokens.Length = 1 then length else 0) }

        for word in words raw do
            let negated = word.Text.Length > 1 && word.Text[0] = '-'
            let body = if negated then word.Text.Substring 1 else word.Text
            let bodyStart = if negated then word.Start + 1 else word.Start
            let colon = body.IndexOf ':'
            let quoteAt = body.IndexOf '"'

            let field =
                if colon > 0 && (quoteAt < 0 || colon < quoteAt) then
                    canonicalField (body.Substring(0, colon))
                else
                    ""

            if field = "" then
                // Mention mistyped fields ("colour:red"), but not things that merely contain a colon, like URLs.
                if colon > 0
                   && (quoteAt < 0 || colon < quoteAt)
                   && body.Substring(0, colon) |> Seq.forall Char.IsLetter
                   && not (body.Substring(colon + 1).StartsWith "/") then
                    warnings.Add $"'{body.Substring(0, colon)}:' is not a search field, so '{body}' was searched as text."

                addText body negated TextField.Any bodyStart body.Length
            else
                let value = body.Substring(colon + 1)
                let values = splitValues value
                let add filter = filters.Add { Filter = filter; Negated = negated; Field = field }
                let invalid () = warnings.Add $"'{value}' is not a valid value for {field}:."

                if values.Length = 0 then
                    // "type:" while still typing: nothing to filter on yet.
                    ()
                else
                    match field with
                    | "type" ->
                        let resolved =
                            values
                            |> Array.choose (fun v ->
                                let mutable c = ModCategory.Unknown
                                if ModCategory.tryOfSlug (v.Replace(' ', '-'), &c) then Some c else None)

                        if resolved.Length = 0 then invalid () else add (QueryFilter.Category resolved)
                    | "tag" -> add (QueryFilter.Tag(values |> Array.map Text.fold))
                    | "author" -> add (QueryFilter.Author(values |> Array.map Text.fold))
                    | "dlc" -> add (QueryFilter.Dlc(values |> Array.map Text.fold))
                    | "origin" ->
                        let resolved = values |> Array.choose parseOrigin
                        if resolved.Length = 0 then invalid () else add (QueryFilter.Origin resolved)
                    | "is" ->
                        match parseState values[0] with
                        | Some flag -> add (QueryFilter.State flag)
                        | None -> invalid ()
                    | "size" ->
                        let op, rest = splitOperator values[0]

                        match parseNumber rest sizeUnits with
                        | Some bytes -> add (QueryFilter.Size(range (if op = "" then ">=" else op) bytes))
                        | None -> invalid ()
                    | "subs" ->
                        let op, rest = splitOperator values[0]

                        match parseNumber rest countUnits with
                        | Some count -> add (QueryFilter.Subscribers(range (if op = "" then ">=" else op) count))
                        | None -> invalid ()
                    | "updated" ->
                        match parseUpdated values[0] now with
                        | Some filter -> add filter
                        | None -> invalid ()
                    | "id" ->
                        let ids =
                            values
                            |> Array.choose (fun v ->
                                match UInt64.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture) with
                                | true, id -> Some id
                                | _ -> None)

                        if ids.Length = 0 then invalid () else add (QueryFilter.Id ids)
                    | "sort" ->
                        match parseSort values[0] with
                        | Some(key, desc) ->
                            sort <- key
                            descending <- desc
                            explicitSort <- true
                        | None -> invalid ()
                    | "title" -> addText value negated TextField.Title bodyStart 0
                    | "desc" -> addText value negated TextField.Description bodyStart 0
                    | _ -> addText body negated TextField.Any bodyStart body.Length

        { Raw = raw
          Terms = terms.ToArray()
          Filters = filters.ToArray()
          Sort = sort
          SortDescending = descending
          HasExplicitSort = explicitSort
          Warnings = warnings.ToArray() }

    /// True when the query has no terms and no filters, i.e. it matches everything.
    [<CompiledName("IsEmpty")>]
    let isEmpty (query: SearchQuery) : bool =
        query.Terms.Length = 0 && query.Filters.Length = 0

    let private formatValue (value: string) =
        if value |> Seq.exists (fun c -> Char.IsWhiteSpace c || c = ',') then "\"" + value + "\"" else value

    /// Returns the raw query with <c>field:value</c> added or removed, leaving the rest of the
    /// text untouched. This is how facet check boxes edit the query the user sees.
    [<CompiledName("SetFilter")>]
    let setFilter (raw: string) (field: string) (value: string) (enabled: bool) : string =
        let raw = if isNull raw then "" else raw
        let canonical = canonicalField field
        let target = Text.fold value

        let isSame (word: Word) =
            let colon = word.Text.IndexOf ':'

            colon > 0
            && word.Text[0] <> '-'
            && canonicalField (word.Text.Substring(0, colon)) = canonical
            && Text.fold (unquote (word.Text.Substring(colon + 1))) = target

        let kept =
            words raw |> Array.filter (fun w -> not (isSame w)) |> Array.map (fun w -> w.Text) |> String.concat " "

        if enabled then
            (if kept = "" then "" else kept + " ") + canonical + ":" + formatValue value
        else
            kept

    /// Returns the raw query with its <c>sort:</c> word replaced (or removed for relevance).
    [<CompiledName("SetSort")>]
    let setSort (raw: string) (key: SortKey) : string =
        let raw = if isNull raw then "" else raw

        let kept =
            words raw
            |> Array.filter (fun w ->
                let colon = w.Text.IndexOf ':'
                not (colon > 0 && canonicalField (w.Text.Substring(0, colon)) = "sort"))
            |> Array.map (fun w -> w.Text)
            |> String.concat " "

        if key = SortKey.Relevance then
            kept
        else
            (if kept = "" then "" else kept + " ") + "sort:" + sortValues[int key]
