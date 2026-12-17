namespace Wrsr.ModManager.Core

open System
open System.Collections.Generic

/// A problem found in the mod setup as a whole.
type Issue =
    { /// Stable machine-readable code such as <c>MISSING_DEPENDENCY</c>.
      Code: string
      /// How serious it is.
      Severity: Severity
      /// One-line summary.
      Title: string
      /// Full explanation.
      Detail: string
      /// What the user can do about it.
      Fix: string
      /// Mods the issue concerns.
      ModIds: uint64[] }

/// The required items a mod is missing.
type DependencyGap =
    { /// The mod that has the requirements.
      ModId: uint64
      /// Required items that are not installed at all.
      Missing: uint64[]
      /// Required items that are installed but not enabled.
      Disabled: uint64[] }

/// Everything the health check looks at.
type AnalysisInput =
    { /// Folder the game is installed in.
      InstallPath: string
      /// Every mod found on disk.
      Mods: InstalledMod[]
      /// Workshop metadata known for installed mods (may be incomplete or empty).
      Workshop: WorkshopItem[]
      /// For each installed Workshop item, the author's update time of the copy on disk.
      InstalledVersions: IReadOnlyDictionary<uint64, DateTimeOffset>
      /// Saved games to check against the installed mods.
      Saves: SaveSummary[] }

/// Health checks over the installed mods.
[<RequireQualifiedAccess>]
module Analysis =

    let private issue code severity title detail fix ids =
        { Code = code
          Severity = severity
          Title = title
          Detail = detail
          Fix = fix
          ModIds = ids }

    let private titleOf (mods: InstalledMod[]) (workshop: WorkshopItem[]) (id: uint64) =
        match mods |> Array.tryFind (fun m -> m.Id = id) with
        | Some m -> m.Title
        | None ->
            match workshop |> Array.tryFind (fun w -> w.Id = id) with
            | Some w -> w.Title
            | None -> id.ToString()

    /// For every installed mod with known Workshop requirements, lists the required items
    /// that are not installed or not enabled. Mods with nothing missing are omitted.
    [<CompiledName("DependencyGaps")>]
    let dependencyGaps (mods: InstalledMod[]) (workshop: WorkshopItem[]) : DependencyGap[] =
        let installed = mods |> Array.map (fun m -> m.Id) |> HashSet
        let enabled = mods |> Array.filter (fun m -> m.Enabled) |> Array.map (fun m -> m.Id) |> HashSet

        workshop
        |> Array.filter (fun w -> installed.Contains w.Id && w.RequiredItems.Length > 0)
        |> Array.choose (fun w ->
            let missing = w.RequiredItems |> Array.filter (fun r -> not (installed.Contains r)) |> Array.distinct
            let disabled = w.RequiredItems |> Array.filter (fun r -> installed.Contains r && not (enabled.Contains r)) |> Array.distinct

            if missing.Length = 0 && disabled.Length = 0 then
                None
            else
                Some
                    { ModId = w.Id
                      Missing = missing
                      Disabled = disabled })

    /// Ids of installed mods whose Workshop copy is newer than the copy on disk.
    [<CompiledName("Outdated")>]
    let outdated (workshop: WorkshopItem[]) (installedVersions: IReadOnlyDictionary<uint64, DateTimeOffset>) : uint64[] =
        workshop
        |> Array.filter (fun w ->
            match installedVersions.TryGetValue w.Id with
            // Steam reports whole seconds; allow a second of slack.
            | true, installedAt -> w.UpdatedUtc > installedAt.AddSeconds 1.0
            | _ -> false)
        |> Array.map (fun w -> w.Id)

    /// The given items plus everything they require, transitively, in an order in which
    /// requirements come before the items that need them. Items without known metadata are
    /// included but cannot be expanded further.
    [<CompiledName("DependencyClosure")>]
    let dependencyClosure (workshop: seq<WorkshopItem>) (ids: seq<uint64>) : uint64[] =
        let known = Dictionary<uint64, WorkshopItem>()

        for w in workshop do
            known[w.Id] <- w

        let ordered = ResizeArray<uint64>()
        let visited = HashSet<uint64>()

        let rec visit (id: uint64) =
            if visited.Add id then
                match known.TryGetValue id with
                | true, w ->
                    for r in w.RequiredItems do
                        visit r
                | _ -> ()

                ordered.Add id

        for id in ids do
            visit id

        ordered.ToArray()

    /// Runs every health check and returns the issues, most serious first.
    [<CompiledName("Run")>]
    let run (input: AnalysisInput) : Issue[] =
        let mods = input.Mods
        let workshop = input.Workshop
        let name = titleOf mods workshop
        let issues = ResizeArray<Issue>()

        // The developers have reported mods silently disappearing when the path has non-ASCII characters.
        if not (isNull input.InstallPath) && input.InstallPath |> Seq.exists (fun c -> c > '\u007f') then
            issues.Add(
                issue
                    "NON_ASCII_PATH"
                    Severity.Warning
                    "The game folder path contains non-English characters"
                    $"'{input.InstallPath}' contains characters outside the basic Latin alphabet. The game can fail to list Workshop items when installed in such a folder."
                    "Move the game to a folder whose full path uses only English letters, digits and spaces."
                    [||]
            )

        // The same item present twice is loaded twice and produces "missing workshop objects" warnings.
        for (id, copies) in mods |> Array.filter (fun m -> m.Enabled && m.Id <> 0UL) |> Array.groupBy (fun m -> m.Id) do
            if copies.Length > 1 then
                issues.Add(
                    issue
                        "DUPLICATE"
                        Severity.Error
                        $"'{name id}' is installed twice"
                        $"Item {id} is active both as a Steam subscription and in the workshop_wip folder. The game loads both copies, which causes missing-object warnings and broken saves."
                        "Disable the managed copy, or unsubscribe from the item in Steam."
                        [| id |]
                )

        for gap in dependencyGaps mods workshop do
            let owner = mods |> Array.tryFind (fun m -> m.Id = gap.ModId)

            // A disabled mod's requirements only matter once it is enabled.
            if owner |> Option.exists (fun m -> m.Enabled) then
                if gap.Missing.Length > 0 then
                    let list = gap.Missing |> Array.map name |> String.concat ", "

                    issues.Add(
                        issue
                            "MISSING_DEPENDENCY"
                            Severity.Error
                            $"'{name gap.ModId}' requires items that are not installed"
                            $"Required and missing: {list}."
                            "Install the required items."
                            (Array.append [| gap.ModId |] gap.Missing)
                    )

                if gap.Disabled.Length > 0 then
                    let list = gap.Disabled |> Array.map name |> String.concat ", "

                    issues.Add(
                        issue
                            "DISABLED_DEPENDENCY"
                            Severity.Warning
                            $"'{name gap.ModId}' requires items that are disabled"
                            $"Required but not enabled: {list}."
                            "Enable the required items."
                            (Array.append [| gap.ModId |] gap.Disabled)
                    )

        let stale = outdated workshop input.InstalledVersions

        if stale.Length > 0 then
            let list = stale |> Array.truncate 5 |> Array.map name |> String.concat ", "
            let more = if stale.Length > 5 then $" and {stale.Length - 5} more" else ""

            issues.Add(
                issue
                    "OUTDATED"
                    Severity.Info
                    (if stale.Length = 1 then "1 mod has an update" else $"{stale.Length} mods have updates")
                    $"Newer versions are on the Workshop for: {list}{more}."
                    "Update the mods."
                    stale
            )

        for m in mods do
            if m.HasPluginDll then
                issues.Add(
                    issue
                        "PLUGIN_DLL"
                        Severity.Info
                        $"'{m.Title}' contains DLL files"
                        "DLL plugins run native code inside the game with your user account's permissions, and usually need a separate mod loader to do anything."
                        "Only keep it if you trust the author."
                        [| m.Id |]
                )

            for p in m.Problems do
                if p.Severity <> Severity.Info then
                    issues.Add(issue p.Code p.Severity $"'{m.Title}': problem with the mod's files" p.Message "Reinstall the mod." [| m.Id |])

        let enabled = mods |> Array.filter (fun m -> m.Enabled) |> Array.map (fun m -> m.Id) |> HashSet
        let installed = mods |> Array.map (fun m -> m.Id) |> HashSet

        for save in input.Saves do
            let missing = save.RequiredMods |> Array.filter (fun id -> not (installed.Contains id))
            let disabled = save.RequiredMods |> Array.filter (fun id -> installed.Contains id && not (enabled.Contains id))

            if missing.Length > 0 then
                issues.Add(
                    issue
                        "SAVE_MISSING_MODS"
                        Severity.Warning
                        (if missing.Length = 1 then
                             $"Save '{save.Name}' needs 1 mod that is not installed"
                         else
                             $"Save '{save.Name}' needs {missing.Length} mods that are not installed")
                        "Loading the save without them removes the affected buildings and vehicles."
                        "Install the missing mods before loading the save."
                        missing
                )

            if disabled.Length > 0 then
                issues.Add(
                    issue
                        "SAVE_DISABLED_MODS"
                        Severity.Warning
                        (if disabled.Length = 1 then
                             $"Save '{save.Name}' needs 1 mod that is disabled"
                         else
                             $"Save '{save.Name}' needs {disabled.Length} mods that are disabled")
                        "Loading the save without them removes the affected buildings and vehicles."
                        "Enable the mods before loading the save."
                        disabled
                )

        issues |> Seq.sortByDescending (fun i -> int i.Severity) |> Seq.toArray
