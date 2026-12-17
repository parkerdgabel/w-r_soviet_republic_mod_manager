namespace Wrsr.ModManager.Core

open System
open System.Text

/// A piece of text with uniform formatting, produced from Steam BBCode.
/// A description is a flat list of runs; line breaks are runs whose text is a newline.
type BBRun =
    { /// The text to show.
      Text: string
      /// Bold.
      Bold: bool
      /// Italic.
      Italic: bool
      /// Underlined.
      Underline: bool
      /// Struck through.
      Strike: bool
      /// Monospace (code blocks).
      Code: bool
      /// Heading level 1–3, or 0 for body text.
      Heading: int
      /// Link target, or an empty string.
      Url: string }

/// Converts Steam Workshop BBCode into formatted runs or plain text.
[<RequireQualifiedAccess>]
module BBCode =

    type private Style =
        { Bold: int
          Italic: int
          Underline: int
          Strike: int
          Code: int
          Heading: int
          Url: string }

    let private plain =
        { Bold = 0
          Italic = 0
          Underline = 0
          Strike = 0
          Code = 0
          Heading = 0
          Url = "" }

    let private known =
        set
            [ "b"; "i"; "u"; "strike"; "s"; "h1"; "h2"; "h3"; "url"; "list"; "olist"; "*"; "code"; "quote"
              "img"; "hr"; "noparse"; "spoiler"; "table"; "tr"; "td"; "th"; "previewyoutube" ]

    /// Parses BBCode into formatted runs. Unknown tags are kept as literal text.
    [<CompiledName("ToRuns")>]
    let toRuns (source: string) : BBRun[] =
        let text = (if isNull source then "" else source).Replace("\r\n", "\n").Replace('\r', '\n')
        let runs = ResizeArray<BBRun>()
        let buffer = StringBuilder()
        let mutable style = plain
        let mutable urlStack: string list = []
        let mutable headingStack: int list = []
        let mutable noParse = false
        let mutable swallowUntil = "" // closing tag whose content is replaced by a placeholder
        let mutable firstCell = true

        let flush () =
            if buffer.Length > 0 then
                runs.Add
                    { Text = buffer.ToString()
                      Bold = style.Bold > 0 || style.Heading > 0
                      Italic = style.Italic > 0
                      Underline = style.Underline > 0
                      Strike = style.Strike > 0
                      Code = style.Code > 0
                      Heading = style.Heading
                      Url = style.Url }

                buffer.Clear() |> ignore

        let endsWithNewline () =
            if buffer.Length > 0 then
                buffer[buffer.Length - 1] = '\n'
            elif runs.Count > 0 then
                runs[runs.Count - 1].Text.EndsWith "\n"
            else
                true

        let newline () =
            if not (endsWithNewline ()) then
                buffer.Append '\n' |> ignore

        let mutable i = 0

        while i < text.Length do
            let ch = text[i]
            let close = if ch = '[' then text.IndexOf(']', i + 1) else -1

            if ch <> '[' || close < 0 then
                if swallowUntil = "" then
                    buffer.Append ch |> ignore

                i <- i + 1
            else
                let inner = text.Substring(i + 1, close - i - 1)
                let closing = inner.StartsWith "/"
                let body = if closing then inner.Substring 1 else inner
                let eq = body.IndexOf '='
                let name = (if eq >= 0 then body.Substring(0, eq) else body).Trim().ToLowerInvariant()
                let arg = if eq >= 0 then body.Substring(eq + 1).Trim().Trim('"') else ""

                if noParse then
                    if closing && name = "noparse" then
                        noParse <- false
                    else
                        buffer.Append(text, i, close - i + 1) |> ignore
                elif swallowUntil <> "" then
                    if closing && name = swallowUntil then
                        swallowUntil <- ""
                elif not (known.Contains name) then
                    buffer.Append(text, i, close - i + 1) |> ignore
                else
                    match name, closing with
                    | "noparse", false -> noParse <- true
                    | "b", c ->
                        flush ()
                        style <- { style with Bold = max 0 (style.Bold + (if c then -1 else 1)) }
                    | "i", c ->
                        flush ()
                        style <- { style with Italic = max 0 (style.Italic + (if c then -1 else 1)) }
                    | "u", c ->
                        flush ()
                        style <- { style with Underline = max 0 (style.Underline + (if c then -1 else 1)) }
                    | ("strike" | "s"), c ->
                        flush ()
                        style <- { style with Strike = max 0 (style.Strike + (if c then -1 else 1)) }
                    | ("code" | "quote" | "spoiler"), c ->
                        if name = "code" then
                            newline ()
                            flush ()
                            style <- { style with Code = max 0 (style.Code + (if c then -1 else 1)) }
                        elif name = "quote" then
                            newline ()
                    | ("h1" | "h2" | "h3"), false ->
                        newline ()
                        flush ()
                        headingStack <- style.Heading :: headingStack
                        style <- { style with Heading = int name[1] - int '0' }
                    | ("h1" | "h2" | "h3"), true ->
                        flush ()

                        match headingStack with
                        | previous :: rest ->
                            style <- { style with Heading = previous }
                            headingStack <- rest
                        | [] -> style <- { style with Heading = 0 }

                        newline ()
                    | "url", false ->
                        flush ()
                        urlStack <- style.Url :: urlStack

                        // [url]https://…[/url] carries its target as content.
                        let target =
                            if arg <> "" then
                                arg
                            else
                                let endTag = text.IndexOf("[/url]", close + 1, StringComparison.OrdinalIgnoreCase)
                                if endTag > close then text.Substring(close + 1, endTag - close - 1).Trim() else ""

                        style <- { style with Url = target }
                    | "url", true ->
                        flush ()

                        match urlStack with
                        | previous :: rest ->
                            style <- { style with Url = previous }
                            urlStack <- rest
                        | [] -> style <- { style with Url = "" }
                    | ("list" | "olist"), _ -> newline ()
                    | "*", false ->
                        newline ()
                        buffer.Append "• " |> ignore
                    | "img", false ->
                        let endTag = text.IndexOf("[/img]", close + 1, StringComparison.OrdinalIgnoreCase)

                        if endTag > close then
                            let target = text.Substring(close + 1, endTag - close - 1).Trim()
                            flush ()
                            let saved = style
                            style <- { style with Url = target }
                            buffer.Append "[image]" |> ignore
                            flush ()
                            style <- saved
                            swallowUntil <- "img"
                    | "previewyoutube", false ->
                        let id = (arg.Split(';')[0]).Trim()
                        flush ()
                        let saved = style
                        style <- { style with Url = "https://www.youtube.com/watch?v=" + id }
                        buffer.Append "[YouTube video]" |> ignore
                        flush ()
                        style <- saved
                        swallowUntil <- "previewyoutube"
                    | "hr", false ->
                        newline ()
                        buffer.Append "────────────────\n" |> ignore
                    | "tr", false ->
                        newline ()
                        firstCell <- true
                    | "tr", true -> newline ()
                    | ("td" | "th"), false ->
                        if not firstCell then
                            buffer.Append " | " |> ignore

                        firstCell <- false
                    | "table", _ -> newline ()
                    | _ -> ()

                i <- close + 1

        flush ()
        runs.ToArray()

    /// Strips all formatting, leaving readable plain text.
    [<CompiledName("ToPlainText")>]
    let toPlainText (source: string) : string =
        let sb = StringBuilder()

        for run in toRuns source do
            sb.Append run.Text |> ignore

        let mutable result = sb.ToString()

        while result.Contains "\n\n\n" do
            result <- result.Replace("\n\n\n", "\n\n")

        result.Trim()
