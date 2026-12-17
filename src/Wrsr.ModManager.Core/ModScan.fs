namespace Wrsr.ModManager.Core

open System

/// One file inside a mod folder.
type ModFileEntry =
    { /// Path relative to the mod folder, using forward slashes.
      RelativePath: string
      /// Size in bytes.
      SizeBytes: int64
      /// Last modification time.
      ModifiedUtc: DateTimeOffset }

/// Everything read from disk about one mod folder, ready to be classified without further I/O.
type ModFolderSnapshot =
    { /// The folder's own name (normally the numeric item id).
      FolderName: string
      /// Full path of the folder.
      Path: string
      /// All files in the folder, recursively.
      Files: ModFileEntry[]
      /// Decoded text of <c>workshopconfig.ini</c>, or an empty string when the file is missing.
      ConfigText: string }

/// Turns a folder snapshot into an <see cref="T:Wrsr.ModManager.Core.InstalledMod"/>.
[<RequireQualifiedAccess>]
module ModScan =

    let private problem code severity message =
        { Code = code
          Message = message
          Severity = severity }

    let private normalize (path: string) =
        (if isNull path then "" else path).Replace('\\', '/').Trim('/')

    let private hasFile (files: Set<string>) (path: string) = files.Contains(path.ToLowerInvariant())

    let private hasFolder (folders: Set<string>) (name: string) =
        folders.Contains((normalize name).ToLowerInvariant())

    /// Classifies a mod folder. <paramref name="origin"/> and <paramref name="enabled"/> are
    /// decided by the caller, which knows where the folder was found.
    [<CompiledName("Classify")>]
    let classify (snapshot: ModFolderSnapshot) (origin: ModOrigin) (enabled: bool) : InstalledMod =
        let files = if isNull snapshot.Files then [||] else snapshot.Files
        let paths = files |> Array.map (fun f -> (normalize f.RelativePath).ToLowerInvariant())
        let fileSet = Set.ofArray paths

        // Every directory that contains at least one file, at any depth.
        let folderSet =
            paths
            |> Seq.collect (fun p ->
                let parts = p.Split('/')
                seq { for n in 1 .. parts.Length - 1 -> String.Join("/", parts, 0, n) })
            |> Set.ofSeq

        let hasConfig = not (String.IsNullOrWhiteSpace snapshot.ConfigText)
        let config = if hasConfig then WorkshopConfig.parse snapshot.ConfigText else WorkshopConfig.empty
        let problems = ResizeArray<ModProblem>()

        let folderId =
            match UInt64.TryParse(snapshot.FolderName, Globalization.NumberStyles.None, Globalization.CultureInfo.InvariantCulture) with
            | true, v -> v
            | _ -> 0UL

        if not hasConfig then
            problems.Add(
                problem "CONFIG_MISSING" Severity.Error "The folder has no workshopconfig.ini, so the game will not recognise it as a mod."
            )
        else
            if config.Category = ModCategory.Unknown then
                problems.Add(
                    problem
                        "TYPE_UNKNOWN"
                        Severity.Warning
                        $"The item type '{config.ItemTypeToken}' is not one the game is known to support."
                )

            if folderId <> 0UL && config.ItemId <> 0UL && folderId <> config.ItemId then
                problems.Add(
                    problem
                        "ID_MISMATCH"
                        Severity.Warning
                        $"The folder is named {folderId} but workshopconfig.ini declares item {config.ItemId}."
                )

        if folderId = 0UL then
            problems.Add(
                problem "FOLDER_NOT_NUMERIC" Severity.Warning "The folder name is not a number; the game only loads numerically named mod folders."
            )

        if files.Length = 0 then
            problems.Add(problem "EMPTY" Severity.Error "The folder contains no files.")

        // Objects the configuration declares, checked against what is actually on disk.
        let objects =
            [| for b in config.Buildings ->
                   { Name = b
                     Kind = ModCategory.Building
                     Present = hasFolder folderSet b }
               for v in config.Vehicles ->
                   { Name = v
                     Kind = ModCategory.Vehicle
                     Present = hasFolder folderSet v }
               for s in config.Scripts ->
                   { Name = s.Name
                     Kind = ModCategory.Script
                     Present = hasFile fileSet (normalize s.Name + ".txt") }
               for e in config.EditorElements ->
                   { Name = e
                     Kind = ModCategory.BuildingEditorElement
                     Present = hasFolder folderSet e } |]

        for o in objects do
            if not o.Present then
                problems.Add(
                    problem "OBJECT_MISSING" Severity.Warning $"Declared object '{o.Name}' has no matching files in the mod."
                )

        // Without a configuration, guess the category from the files so the mod is still browsable.
        let category =
            if hasConfig && config.Category <> ModCategory.Unknown then
                config.Category
            elif paths |> Array.exists (fun p -> p.EndsWith("/building.ini", StringComparison.Ordinal)) then
                ModCategory.Building
            elif paths |> Array.exists (fun p -> p.EndsWith("/script.ini", StringComparison.Ordinal)) then
                ModCategory.Vehicle
            else
                ModCategory.Unknown

        let hasDll = paths |> Array.exists (fun p -> p.EndsWith(".dll", StringComparison.Ordinal))

        let preview =
            if hasFile fileSet GameIds.PreviewFileName then
                IO.Path.Combine(snapshot.Path, GameIds.PreviewFileName)
            else
                ""

        let updated =
            if files.Length = 0 then
                DateTimeOffset.MinValue
            else
                files |> Array.map (fun f -> f.ModifiedUtc) |> Array.max

        // The folder name is what the game and the manager address the mod by.
        { Id = (if folderId <> 0UL then folderId else config.ItemId)
          Title = (if String.IsNullOrWhiteSpace config.Name then snapshot.FolderName else config.Name.Trim())
          Description = config.Description
          Category = category
          Origin = origin
          OwnerId = config.OwnerId
          Tags = [||]
          Objects = objects
          SkinTargets = config.SkinTargets |> Array.map (fun s -> s.Object + "|" + s.Material)
          Path = snapshot.Path
          SizeBytes = files |> Array.sumBy (fun f -> f.SizeBytes)
          FileCount = files.Length
          UpdatedUtc = updated
          Enabled = enabled
          HasPluginDll = hasDll
          PreviewPath = preview
          Problems = problems.ToArray() }
