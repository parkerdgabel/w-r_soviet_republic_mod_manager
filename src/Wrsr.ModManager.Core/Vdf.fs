namespace Wrsr.ModManager.Core

open System
open System.Globalization
open System.Text

/// A node of a Valve KeyValues ("VDF"/"ACF") text file.
[<RequireQualifiedAccess>]
type VdfNode =
    /// A leaf string value.
    | Value of string
    /// A nested section; keys keep their file order and may repeat.
    | Section of (string * VdfNode) list

/// What Steam records about an installed application in <c>appmanifest_&lt;id&gt;.acf</c>.
type SteamAppManifest =
    { /// Application id.
      AppId: uint32
      /// Display name.
      Name: string
      /// Folder name under <c>steamapps/common</c>.
      InstallDir: string
      /// Build id of the installed version.
      BuildId: string }

/// What Steam records about one downloaded Workshop item in <c>appworkshop_&lt;id&gt;.acf</c>.
type SteamWorkshopItemState =
    { /// Published file id.
      Id: uint64
      /// Size on disk in bytes.
      SizeBytes: int64
      /// When the installed copy was last updated by its author.
      TimeUpdated: DateTimeOffset }

/// Reader for Valve KeyValues text files.
[<RequireQualifiedAccess>]
module Vdf =

    type private Tok =
        | Str of string
        | Open
        | Close

    let private lex (text: string) : Tok list =
        let result = ResizeArray<Tok>()
        let mutable i = 0

        while i < text.Length do
            let ch = text[i]

            if Char.IsWhiteSpace ch then
                i <- i + 1
            elif ch = '/' && i + 1 < text.Length && text[i + 1] = '/' then
                while i < text.Length && text[i] <> '\n' do
                    i <- i + 1
            elif ch = '{' then
                result.Add Open
                i <- i + 1
            elif ch = '}' then
                result.Add Close
                i <- i + 1
            elif ch = '"' then
                let sb = StringBuilder()
                i <- i + 1
                let mutable closed = false

                while not closed && i < text.Length do
                    let c = text[i]

                    if c = '\\' && i + 1 < text.Length then
                        match text[i + 1] with
                        | 'n' -> sb.Append '\n' |> ignore
                        | 't' -> sb.Append '\t' |> ignore
                        | other -> sb.Append other |> ignore

                        i <- i + 2
                    elif c = '"' then
                        closed <- true
                        i <- i + 1
                    else
                        sb.Append c |> ignore
                        i <- i + 1

                result.Add(Str(sb.ToString()))
            else
                let start = i

                while i < text.Length
                      && not (Char.IsWhiteSpace text[i])
                      && text[i] <> '{'
                      && text[i] <> '}'
                      && text[i] <> '"' do
                    i <- i + 1

                result.Add(Str(text.Substring(start, i - start)))

        List.ofSeq result

    let rec private parseEntries (tokens: Tok list) (acc: (string * VdfNode) list) : (string * VdfNode) list * Tok list =
        match tokens with
        | [] -> List.rev acc, []
        | Close :: rest -> List.rev acc, rest
        | Str key :: Open :: rest ->
            let children, remaining = parseEntries rest []
            parseEntries remaining ((key, VdfNode.Section children) :: acc)
        | Str key :: Str value :: rest -> parseEntries rest ((key, VdfNode.Value value) :: acc)
        | _ :: rest ->
            // A key with no value or a stray brace: skip it rather than fail.
            parseEntries rest acc

    /// Parses KeyValues text into a root section. Malformed input yields as much as could be read.
    [<CompiledName("Parse")>]
    let parse (text: string) : VdfNode =
        let entries, _ = parseEntries (lex (if isNull text then "" else text)) []
        VdfNode.Section entries

    /// Finds a direct child by key, ignoring case.
    let tryChild (key: string) (node: VdfNode) : VdfNode option =
        match node with
        | VdfNode.Section entries ->
            entries
            |> List.tryFind (fun (k, _) -> String.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            |> Option.map snd
        | VdfNode.Value _ -> None

    /// Follows a path of keys from a node.
    let tryPath (path: string list) (node: VdfNode) : VdfNode option =
        path |> List.fold (fun current key -> current |> Option.bind (tryChild key)) (Some node)

    /// The string value of a direct child, or an empty string.
    let childValue (key: string) (node: VdfNode) : string =
        match tryChild key node with
        | Some(VdfNode.Value v) -> v
        | _ -> ""

    /// The entries of a section; empty for a value.
    let entries (node: VdfNode) : (string * VdfNode) list =
        match node with
        | VdfNode.Section e -> e
        | VdfNode.Value _ -> []

/// Extracts the facts the manager needs from Steam's own bookkeeping files.
[<RequireQualifiedAccess>]
module SteamFiles =

    let private parseInt64 (s: string) =
        match Int64.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture) with
        | true, v -> v
        | _ -> 0L

    /// Library folders listed in <c>libraryfolders.vdf</c>. Handles both the current layout
    /// (numbered sections with a <c>path</c> key) and the older one (numbered string values).
    [<CompiledName("LibraryPaths")>]
    let libraryPaths (libraryFoldersVdf: string) : string[] =
        let root = Vdf.parse libraryFoldersVdf

        let container =
            match Vdf.tryChild "libraryfolders" root with
            | Some n -> n
            | None ->
                match Vdf.tryChild "LibraryFolders" root with
                | Some n -> n
                | None -> root

        Vdf.entries container
        |> List.choose (fun (key, node) ->
            let numbered = key |> Seq.forall Char.IsDigit && key.Length > 0

            match node with
            | VdfNode.Section _ when numbered ->
                match Vdf.childValue "path" node with
                | "" -> None
                | p -> Some p
            | VdfNode.Value v when numbered && v <> "" -> Some v
            | _ -> None)
        |> List.distinct
        |> List.toArray

    /// Reads an <c>appmanifest_&lt;id&gt;.acf</c> file. Returns false when the text has no <c>AppState</c> section.
    [<CompiledName("TryReadAppManifest")>]
    let tryReadAppManifest (acf: string, [<System.Runtime.InteropServices.Out>] manifest: byref<SteamAppManifest>) : bool =
        match Vdf.tryChild "AppState" (Vdf.parse acf) with
        | Some state ->
            manifest <-
                { AppId = uint32 (parseInt64 (Vdf.childValue "appid" state))
                  Name = Vdf.childValue "name" state
                  InstallDir = Vdf.childValue "installdir" state
                  BuildId = Vdf.childValue "buildid" state }

            true
        | None ->
            manifest <-
                { AppId = 0u
                  Name = ""
                  InstallDir = ""
                  BuildId = "" }

            false

    /// The Workshop items Steam has installed, from <c>appworkshop_&lt;id&gt;.acf</c>.
    [<CompiledName("WorkshopItems")>]
    let workshopItems (acf: string) : SteamWorkshopItemState[] =
        match Vdf.tryPath [ "AppWorkshop"; "WorkshopItemsInstalled" ] (Vdf.parse acf) with
        | Some installed ->
            Vdf.entries installed
            |> List.choose (fun (key, node) ->
                match UInt64.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture) with
                | true, id ->
                    Some
                        { Id = id
                          SizeBytes = parseInt64 (Vdf.childValue "size" node)
                          TimeUpdated = DateTimeOffset.FromUnixTimeSeconds(parseInt64 (Vdf.childValue "timeupdated" node)) }
                | _ -> None)
            |> List.toArray
        | None -> [||]

    /// SteamID64 of the account that most recently signed in, from <c>config/loginusers.vdf</c>;
    /// 0 when the file lists no users.
    [<CompiledName("MostRecentUser")>]
    let mostRecentUser (loginUsersVdf: string) : uint64 =
        match Vdf.tryChild "users" (Vdf.parse loginUsersVdf) with
        | Some users ->
            let parsed =
                Vdf.entries users
                |> List.choose (fun (key, node) ->
                    match UInt64.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture) with
                    | true, id -> Some(id, Vdf.childValue "MostRecent" node = "1")
                    | _ -> None)

            match parsed |> List.tryFind snd with
            | Some(id, _) -> id
            | None ->
                match parsed with
                | (id, _) :: _ -> id
                | [] -> 0UL
        | None -> 0UL
