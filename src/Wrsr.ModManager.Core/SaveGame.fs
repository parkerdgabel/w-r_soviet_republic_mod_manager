namespace Wrsr.ModManager.Core

open System
open System.Text

/// A Workshop object referenced by a saved game.
type SaveReference =
    { /// Id of the mod providing the object.
      ModId: uint64
      /// Name of the object inside the mod, or an empty string when the save references the mod as a whole.
      ObjectName: string }

/// What a saved game needs in order to load completely.
type SaveSummary =
    { /// Save name (its folder name).
      Name: string
      /// Folder or archive the save lives in.
      Path: string
      /// When the save was last written.
      SavedUtc: DateTimeOffset
      /// Distinct mods the save references, in ascending id order.
      RequiredMods: uint64[]
      /// Every object reference found in the save.
      References: SaveReference[]
      /// Id of the Workshop map the save was started from, or 0.
      OriginalMapId: uint64 }

/// Finds the mods a saved game depends on.
///
/// The save's <c>header.bin</c> lists the type name of every modded building and vehicle as an
/// ASCII path such as <c>workshop_subscribed/2847561234/my_building</c>. Rather than rely on the
/// header's fixed offsets, which have moved between game versions, the reader scans for those paths.
[<RequireQualifiedAccess>]
module SaveGame =

    let private prefixes =
        [| Encoding.ASCII.GetBytes "workshop_subscribed/"; Encoding.ASCII.GetBytes "workshop_wip/" |]

    let private isDigit (b: byte) = b >= byte '0' && b <= byte '9'

    let private isNameByte (b: byte) =
        (b >= byte 'a' && b <= byte 'z')
        || (b >= byte 'A' && b <= byte 'Z')
        || isDigit b
        || b = byte '_'
        || b = byte '-'
        || b = byte '.'
        || b = byte ' '

    let private startsWithAt (data: byte[]) (offset: int) (pattern: byte[]) =
        if offset + pattern.Length > data.Length then
            false
        else
            let mutable same = true
            let mutable k = 0

            while same && k < pattern.Length do
                if data[offset + k] <> pattern[k] then
                    same <- false

                k <- k + 1

            same

    /// Scans binary or text data for Workshop object paths.
    [<CompiledName("ExtractReferences")>]
    let extractReferences (data: byte[]) : SaveReference[] =
        let data = if isNull data then [||] else data
        let found = ResizeArray<SaveReference>()
        let mutable i = 0

        while i < data.Length do
            match prefixes |> Array.tryFind (startsWithAt data i) with
            | None -> i <- i + 1
            | Some prefix ->
                let mutable p = i + prefix.Length
                let idStart = p

                while p < data.Length && isDigit data[p] do
                    p <- p + 1

                let idText = Encoding.ASCII.GetString(data, idStart, p - idStart)

                match UInt64.TryParse(idText, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
                | true, id when id <> 0UL ->
                    let mutable name = ""

                    if p < data.Length && (data[p] = byte '/' || data[p] = byte '\\') then
                        let nameStart = p + 1
                        p <- nameStart

                        while p < data.Length && isNameByte data[p] do
                            p <- p + 1

                        name <- Encoding.ASCII.GetString(data, nameStart, p - nameStart).Trim()

                    found.Add { ModId = id; ObjectName = name }
                | _ -> ()

                i <- max p (i + 1)

        found.ToArray() |> Array.distinct

    /// Reads <c>$OriginalMapName</c> from a save's <c>script.ini</c>; 0 when the save was not
    /// started from a Workshop map.
    [<CompiledName("OriginalMapId")>]
    let originalMapId (scriptIni: string) : uint64 =
        let text = if isNull scriptIni then "" else scriptIni
        let key = "$OriginalMapName"
        let at = text.IndexOf(key, StringComparison.OrdinalIgnoreCase)

        if at < 0 then
            0UL
        else
            let lineEnd =
                match text.IndexOfAny([| '\r'; '\n' |], at) with
                | -1 -> text.Length
                | e -> e

            let value = text.Substring(at + key.Length, lineEnd - at - key.Length)

            match extractReferences (Encoding.ASCII.GetBytes value) with
            | [||] -> 0UL
            | refs -> refs[0].ModId

    /// Combines everything known about one save.
    [<CompiledName("Summarize")>]
    let summarize (name: string) (path: string) (savedUtc: DateTimeOffset) (headerBin: byte[]) (scriptIni: string) : SaveSummary =
        let references = extractReferences headerBin
        let mapId = originalMapId scriptIni

        let mods =
            references
            |> Array.map (fun r -> r.ModId)
            |> Array.append (if mapId <> 0UL then [| mapId |] else [||])
            |> Array.distinct
            |> Array.sort

        { Name = name
          Path = path
          SavedUtc = savedUtc
          RequiredMods = mods
          References = references
          OriginalMapId = mapId }
