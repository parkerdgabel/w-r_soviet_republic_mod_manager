namespace Wrsr.ModManager.Core

open System
open System.Text

/// The byte encoding a text file was found in, so it can be written back unchanged.
type TextEncodingKind =
    /// UTF-8 without a byte-order mark (what the game writes).
    | Utf8 = 0
    /// UTF-8 with a byte-order mark.
    | Utf8Bom = 1
    /// Legacy Cyrillic code page 1251.
    | Windows1251 = 2

/// A text file's content together with the encoding it was stored in.
type DecodedText =
    { /// The decoded text.
      Text: string
      /// The encoding the bytes were in.
      Encoding: TextEncodingKind }

/// A script declared with <c>$OBJECT_SCRIPT</c>.
type ScriptObject =
    { /// Script name; the file is <c>&lt;name&gt;.txt</c>.
      Name: string
      /// Tooltip shown in game.
      Tooltip: string }

/// A vehicle skin declared with <c>$TARGET_OBJECT_SKIN</c>.
type SkinTarget =
    { /// The object folder the skin applies to.
      Object: string
      /// The material file providing the skin.
      Material: string }

/// The parsed content of a mod's <c>workshopconfig.ini</c>.
type WorkshopConfig =
    { /// <c>$ITEM_ID</c>, or 0 when missing.
      ItemId: uint64
      /// <c>$OWNER_ID</c>, or 0 when missing.
      OwnerId: uint64
      /// The raw <c>$ITEM_TYPE</c> token.
      ItemTypeToken: string
      /// The category the token maps to.
      Category: ModCategory
      /// <c>$VISIBILITY</c> in the game's numbering (0 private, 1 friends, 2 public), or -1 when missing.
      Visibility: int
      /// The numeric values that follow <c>$TAGS</c>.
      TagNumbers: int[]
      /// Sub-folders declared with <c>$OBJECT_BUILDING</c>.
      Buildings: string[]
      /// Sub-folders declared with <c>$OBJECT_VEHICLE</c>.
      Vehicles: string[]
      /// Scripts declared with <c>$OBJECT_SCRIPT</c>.
      Scripts: ScriptObject[]
      /// Sub-folders declared with <c>$OBJECT_BUILDING_EDITOR_ELEMENT</c>.
      EditorElements: string[]
      /// Skins declared with <c>$TARGET_OBJECT_SKIN</c>.
      SkinTargets: SkinTarget[]
      /// <c>$ITEM_NAME</c>.
      Name: string
      /// <c>$ITEM_DESC</c>, in Steam BBCode.
      Description: string
      /// True when the file ends with <c>$END</c> (some real files omit it).
      HasEnd: bool
      /// Tokens the parser did not recognise, kept for diagnostics.
      UnknownTokens: string[] }

/// Reads and rewrites the <c>workshopconfig.ini</c> file found at the root of every mod.
[<RequireQualifiedAccess>]
module WorkshopConfig =

    [<Struct>]
    type private Lexeme =
        { Value: string
          Quoted: bool
          Start: int
          End: int }

    let private lex (text: string) : Lexeme[] =
        let result = ResizeArray<Lexeme>()
        let mutable i = 0

        while i < text.Length do
            let ch = text[i]

            if Char.IsWhiteSpace ch then
                i <- i + 1
            elif ch = '"' then
                // Quoted values run to the next quote and may span many lines.
                let start = i
                let close = text.IndexOf('"', i + 1)
                let finish = if close < 0 then text.Length else close

                result.Add
                    { Value = text.Substring(i + 1, finish - i - 1)
                      Quoted = true
                      Start = start
                      End = min text.Length (finish + 1) }

                i <- finish + 1
            else
                let start = i

                while i < text.Length && not (Char.IsWhiteSpace text[i]) do
                    i <- i + 1

                result.Add
                    { Value = text.Substring(start, i - start)
                      Quoted = false
                      Start = start
                      End = i }

        result.ToArray()

    let private isKey (l: Lexeme) =
        not l.Quoted && l.Value.Length > 1 && l.Value[0] = '$'

    let private parseUInt64 (s: string) =
        match UInt64.TryParse(s, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
        | true, v -> v
        | _ -> 0UL

    let private parseInt (s: string) =
        match Int32.TryParse(s, Globalization.NumberStyles.AllowLeadingSign, Globalization.CultureInfo.InvariantCulture) with
        | true, v -> Some v
        | _ -> None

    /// An empty configuration, used when a mod has no readable <c>workshopconfig.ini</c>.
    [<CompiledName("Empty")>]
    let empty: WorkshopConfig =
        { ItemId = 0UL
          OwnerId = 0UL
          ItemTypeToken = ""
          Category = ModCategory.Unknown
          Visibility = -1
          TagNumbers = [||]
          Buildings = [||]
          Vehicles = [||]
          Scripts = [||]
          EditorElements = [||]
          SkinTargets = [||]
          Name = ""
          Description = ""
          HasEnd = false
          UnknownTokens = [||] }

    /// Parses the text of a <c>workshopconfig.ini</c>. The parser never throws: unknown
    /// tokens are collected, missing values keep their defaults and a missing <c>$END</c> is tolerated.
    [<CompiledName("Parse")>]
    let parse (text: string) : WorkshopConfig =
        let lexemes = lex (if isNull text then "" else text)
        let buildings = ResizeArray<string>()
        let vehicles = ResizeArray<string>()
        let scripts = ResizeArray<ScriptObject>()
        let editorElements = ResizeArray<string>()
        let skins = ResizeArray<SkinTarget>()
        let tags = ResizeArray<int>()
        let unknown = ResizeArray<string>()
        let mutable config = empty
        let mutable i = 0
        let mutable ended = false

        while not ended && i < lexemes.Length do
            if not (isKey lexemes[i]) then
                // A stray value with no key in front of it.
                i <- i + 1
            else
                let key = lexemes[i].Value.ToUpperInvariant()
                let args = ResizeArray<string>()
                i <- i + 1

                while i < lexemes.Length && not (isKey lexemes[i]) do
                    args.Add lexemes[i].Value
                    i <- i + 1

                let first = if args.Count > 0 then args[0] else ""

                match key with
                | "$ITEM_ID" -> config <- { config with ItemId = parseUInt64 first }
                | "$OWNER_ID" -> config <- { config with OwnerId = parseUInt64 first }
                | "$ITEM_TYPE" ->
                    config <-
                        { config with
                            ItemTypeToken = first
                            Category = ModCategory.ofToken first }
                | "$VISIBILITY" ->
                    config <-
                        { config with
                            Visibility = parseInt first |> Option.defaultValue -1 }
                | "$TAGS" -> args |> Seq.choose parseInt |> tags.AddRange
                | "$OBJECT_BUILDING" -> if first <> "" then buildings.Add first
                | "$OBJECT_VEHICLE" -> if first <> "" then vehicles.Add first
                | "$OBJECT_SCRIPT" ->
                    if first <> "" then
                        scripts.Add
                            { Name = first
                              Tooltip = (if args.Count > 1 then args[1] else "") }
                | "$OBJECT_BUILDING_EDITOR_ELEMENT" -> if first <> "" then editorElements.Add first
                | "$TARGET_OBJECT_SKIN" ->
                    if first <> "" then
                        skins.Add
                            { Object = first
                              Material = (if args.Count > 1 then args[1] else "") }
                | "$ITEM_NAME" -> config <- { config with Name = String.Join(" ", args) }
                | "$ITEM_DESC" -> config <- { config with Description = String.Join(" ", args) }
                | "$END" ->
                    config <- { config with HasEnd = true }
                    ended <- true
                | other -> unknown.Add other

        { config with
            TagNumbers = tags.ToArray()
            Buildings = buildings.ToArray()
            Vehicles = vehicles.ToArray()
            Scripts = scripts.ToArray()
            EditorElements = editorElements.ToArray()
            SkinTargets = skins.ToArray()
            UnknownTokens = unknown.ToArray() }

    /// Returns the text with <c>$OWNER_ID</c> set to <paramref name="ownerId"/>. Every other
    /// byte of the file is preserved; when the token is absent it is added on a line of its own.
    [<CompiledName("SetOwnerId")>]
    let setOwnerId (text: string) (ownerId: uint64) : string =
        let text = if isNull text then "" else text
        let lexemes = lex text
        let value = ownerId.ToString(Globalization.CultureInfo.InvariantCulture)
        let newline = if text.Contains "\r\n" then "\r\n" else "\n"

        let index =
            lexemes
            |> Array.tryFindIndex (fun l -> isKey l && String.Equals(l.Value, "$OWNER_ID", StringComparison.OrdinalIgnoreCase))

        match index with
        | Some k when k + 1 < lexemes.Length && not (isKey lexemes[k + 1]) ->
            let arg = lexemes[k + 1]
            text.Substring(0, arg.Start) + value + text.Substring arg.End
        | Some k ->
            // The token is there but has no value.
            let key = lexemes[k]
            text.Substring(0, key.End) + " " + value + text.Substring key.End
        | None ->
            // Insert after the $ITEM_ID line when there is one, otherwise at the top.
            let idIndex =
                lexemes
                |> Array.tryFindIndex (fun l -> isKey l && String.Equals(l.Value, "$ITEM_ID", StringComparison.OrdinalIgnoreCase))

            match idIndex with
            | Some k ->
                let after = if k + 1 < lexemes.Length && not (isKey lexemes[k + 1]) then lexemes[k + 1].End else lexemes[k].End
                text.Substring(0, after) + newline + "$OWNER_ID " + value + text.Substring after
            | None -> "$OWNER_ID " + value + newline + text

    let private strictUtf8 = UTF8Encoding(false, true)

    let private windows1251 =
        lazy
            (Encoding.RegisterProvider CodePagesEncodingProvider.Instance
             Encoding.GetEncoding 1251)

    /// Decodes file bytes as UTF-8 (with or without a byte-order mark), falling back to
    /// Windows-1251 when the bytes are not valid UTF-8.
    [<CompiledName("Decode")>]
    let decode (bytes: byte[]) : DecodedText =
        let bytes = if isNull bytes then [||] else bytes

        if bytes.Length >= 3 && bytes[0] = 0xEFuy && bytes[1] = 0xBBuy && bytes[2] = 0xBFuy then
            { Text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
              Encoding = TextEncodingKind.Utf8Bom }
        else
            try
                { Text = strictUtf8.GetString bytes
                  Encoding = TextEncodingKind.Utf8 }
            with :? DecoderFallbackException ->
                { Text = windows1251.Value.GetString bytes
                  Encoding = TextEncodingKind.Windows1251 }

    /// Encodes text back into the encoding it was read in.
    [<CompiledName("Encode")>]
    let encode (text: string) (encoding: TextEncodingKind) : byte[] =
        let text = if isNull text then "" else text

        match encoding with
        | TextEncodingKind.Utf8Bom -> Array.append [| 0xEFuy; 0xBBuy; 0xBFuy |] (Encoding.UTF8.GetBytes text)
        | TextEncodingKind.Windows1251 -> windows1251.Value.GetBytes text
        | _ -> Encoding.UTF8.GetBytes text

    /// Decodes and parses the bytes of a <c>workshopconfig.ini</c> file.
    [<CompiledName("ParseBytes")>]
    let parseBytes (bytes: byte[]) : WorkshopConfig = parse (decode bytes).Text

    /// Produces the text of a minimal, valid <c>workshopconfig.ini</c> for a locally created item.
    [<CompiledName("Render")>]
    let render (config: WorkshopConfig) : string =
        let sb = StringBuilder()
        let line (s: string) = sb.Append(s).Append("\r\n") |> ignore
        let clean (s: string) = (if isNull s then "" else s).Replace("\"", "'")
        line $"$ITEM_ID {config.ItemId}"
        line $"$OWNER_ID {config.OwnerId}"

        if config.ItemTypeToken <> "" then
            line $"$ITEM_TYPE {config.ItemTypeToken}"

        line $"$VISIBILITY {max config.Visibility 0}"

        if config.TagNumbers.Length > 0 then
            line ("$TAGS " + String.Join(" ", config.TagNumbers))

        for b in config.Buildings do
            line $"$OBJECT_BUILDING {b}"

        for v in config.Vehicles do
            line $"$OBJECT_VEHICLE {v}"

        for s in config.Scripts do
            line $"$OBJECT_SCRIPT {s.Name} \"{clean s.Tooltip}\""

        for e in config.EditorElements do
            line $"$OBJECT_BUILDING_EDITOR_ELEMENT {e}"

        for s in config.SkinTargets do
            line $"$TARGET_OBJECT_SKIN {s.Object} {s.Material}"

        line $"$ITEM_NAME \"{clean config.Name}\""
        line $"$ITEM_DESC \"{clean config.Description}\""
        line "$END"
        sb.ToString()
