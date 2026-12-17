namespace Wrsr.ModManager.Core

open System
open System.Globalization
open System.Text

/// A word found in a piece of text, with where it sits in the original string.
[<Struct>]
type TokenSpan =
    { /// The folded (lower-case, accent-free, transliterated) form used for matching.
      Token: string
      /// Offset of the word in the original text.
      Start: int
      /// Length of the word in the original text.
      Length: int }

/// Text normalisation shared by the search engine and the parsers.
[<RequireQualifiedAccess>]
module Text =

    // Cyrillic → Latin, so that "zil" finds "ЗИЛ" and "kamaz" finds "КамАЗ".
    let private cyrillic =
        dict
            [ 'а', "a"; 'б', "b"; 'в', "v"; 'г', "g"; 'д', "d"; 'е', "e"; 'ё', "e"; 'ж', "zh"
              'з', "z"; 'и', "i"; 'й', "i"; 'к', "k"; 'л', "l"; 'м', "m"; 'н', "n"; 'о', "o"
              'п', "p"; 'р', "r"; 'с', "s"; 'т', "t"; 'у', "u"; 'ф', "f"; 'х', "kh"; 'ц', "ts"
              'ч', "ch"; 'ш', "sh"; 'щ', "shch"; 'ъ', ""; 'ы', "y"; 'ь', ""; 'э', "e"; 'ю', "yu"
              'я', "ya"; 'і', "i"; 'ї', "yi"; 'є', "ye"; 'ґ', "g"; 'ў', "u" ]

    // Letters that Unicode decomposition does not reduce to ASCII.
    let private special =
        dict
            [ 'ß', "ss"; 'æ', "ae"; 'œ', "oe"; 'ø', "o"; 'đ', "d"; 'ł', "l"; 'þ', "th"; 'ð', "d" ]

    /// Lower-cases text, strips accents and transliterates Cyrillic to Latin.
    /// Two strings that fold to the same value are considered equal by search.
    [<CompiledName("Fold")>]
    let fold (value: string) : string =
        if String.IsNullOrEmpty value then
            ""
        else
            let lowered = value.ToLowerInvariant()
            let sb = StringBuilder(lowered.Length)

            for ch in lowered do
                match cyrillic.TryGetValue ch with
                | true, latin -> sb.Append latin |> ignore
                | _ ->
                    match special.TryGetValue ch with
                    | true, s -> sb.Append s |> ignore
                    | _ ->
                        if ch < '\u0080' then
                            sb.Append ch |> ignore
                        else
                            // Decompose "é" into "e" + combining accent and keep only the base letter.
                            for d in ch.ToString().Normalize(NormalizationForm.FormD) do
                                if CharUnicodeInfo.GetUnicodeCategory d <> UnicodeCategory.NonSpacingMark then
                                    sb.Append d |> ignore

            sb.ToString()

    let private isWordChar (ch: char) = Char.IsLetterOrDigit ch

    /// Splits text into words, keeping each word's position in the original string.
    /// Words are runs of letters and digits; everything else separates them.
    [<CompiledName("TokenizeWithSpans")>]
    let tokenizeWithSpans (value: string) : TokenSpan[] =
        if String.IsNullOrEmpty value then
            [||]
        else
            let result = ResizeArray<TokenSpan>()
            let mutable i = 0

            while i < value.Length do
                if isWordChar value[i] then
                    let start = i

                    while i < value.Length && isWordChar value[i] do
                        i <- i + 1

                    let folded = fold (value.Substring(start, i - start))

                    if folded.Length > 0 then
                        result.Add
                            { Token = folded
                              Start = start
                              Length = i - start }
                else
                    i <- i + 1

            result.ToArray()

    /// Splits text into folded words.
    [<CompiledName("Tokenize")>]
    let tokenize (value: string) : string[] =
        tokenizeWithSpans value |> Array.map (fun t -> t.Token)

    /// Edit distance between two words counting insertions, deletions, substitutions and
    /// swaps of neighbouring letters. Returns <paramref name="maxDistance"/> + 1 as soon as
    /// the distance is known to exceed the limit, which keeps typo matching cheap.
    [<CompiledName("EditDistance")>]
    let editDistance (a: string) (b: string) (maxDistance: int) : int =
        let a = if isNull a then "" else a
        let b = if isNull b then "" else b
        let over = maxDistance + 1

        if abs (a.Length - b.Length) > maxDistance then
            over
        elif a.Length = 0 then
            b.Length
        elif b.Length = 0 then
            a.Length
        else
            let mutable prev2 = Array.zeroCreate<int> (b.Length + 1)
            let mutable prev = Array.init (b.Length + 1) id
            let mutable cur = Array.zeroCreate<int> (b.Length + 1)
            let mutable exceeded = false
            let mutable i = 1

            while not exceeded && i <= a.Length do
                cur[0] <- i
                let mutable rowMin = cur[0]

                for j in 1 .. b.Length do
                    let cost = if a[i - 1] = b[j - 1] then 0 else 1
                    let mutable d = min (min (prev[j] + 1) (cur[j - 1] + 1)) (prev[j - 1] + cost)

                    if i > 1 && j > 1 && a[i - 1] = b[j - 2] && a[i - 2] = b[j - 1] then
                        d <- min d (prev2[j - 2] + 1)

                    cur[j] <- d

                    if d < rowMin then
                        rowMin <- d

                if rowMin > maxDistance then
                    exceeded <- true
                else
                    let t = prev2
                    prev2 <- prev
                    prev <- cur
                    cur <- t
                    i <- i + 1

            if exceeded then over else min prev[b.Length] over

    /// Number of typos tolerated for a word of the given length: none for short words,
    /// one for medium words, two for long ones.
    [<CompiledName("AllowedTypos")>]
    let allowedTypos (length: int) : int =
        if length < 4 then 0
        elif length < 8 then 1
        else 2

    /// Formats a byte count for people ("12.4 MB").
    [<CompiledName("FormatSize")>]
    let formatSize (bytes: int64) : string =
        let units = [| "B"; "KB"; "MB"; "GB"; "TB" |]
        let mutable value = float (max bytes 0L)
        let mutable u = 0

        while value >= 1024.0 && u < units.Length - 1 do
            value <- value / 1024.0
            u <- u + 1

        if u = 0 then
            String.Format(CultureInfo.InvariantCulture, "{0:0} {1}", value, units[u])
        else
            String.Format(CultureInfo.InvariantCulture, "{0:0.#} {1}", value, units[u])
