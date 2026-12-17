namespace Wrsr.ModManager.Core

open System

/// The kind of content a mod provides. The first eight values are exactly the
/// item types the game writes into <c>workshopconfig.ini</c>.
type ModCategory =
    /// Placeable buildings (<c>WORKSHOP_ITEMTYPE_BUILDING</c>).
    | Building = 0
    /// Road, rail, water and air vehicles (<c>WORKSHOP_ITEMTYPE_VEHICLE</c>).
    | Vehicle = 1
    /// Maps (<c>WORKSHOP_ITEMTYPE_LANDSCAPE</c>).
    | Landscape = 2
    /// Alternative textures for buildings (<c>WORKSHOP_ITEMTYPE_BUILDINGSKIN</c>).
    | BuildingSkin = 3
    /// Alternative liveries for vehicles (<c>WORKSHOP_ITEMTYPE_VEHICLESKIN</c>).
    | VehicleSkin = 4
    /// Game scripts and, by convention, DLL plugin mods (<c>WORKSHOP_ITEMTYPE_SCRIPT</c>).
    | Script = 5
    /// Translations and text changes (<c>WORKSHOP_ITEMTYPE_TEXT</c>).
    | Text = 6
    /// Parts for the in-game building editor (<c>WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT</c>).
    | BuildingEditorElement = 7
    /// Loose files overlaid on <c>media_soviet</c> (textures, music); not a Workshop type.
    | LoosePack = 8
    /// The item type could not be determined.
    | Unknown = 9

/// Where a copy of the game came from.
type StorePlatform =
    /// Installed through the Steam client.
    | Steam = 0
    /// Installed through GOG Galaxy or a GOG offline installer.
    | Gog = 1
    /// Installed through the Epic Games launcher.
    | Epic = 2
    /// A plain folder the user pointed the manager at.
    | Standalone = 3

/// Who is responsible for a mod's files, which decides what the manager may do with it.
type ModOrigin =
    /// Subscribed in the Steam client; Steam owns the files and loads them unconditionally.
    | SteamSubscribed = 0
    /// Stored in the manager's library and deployed into <c>workshop_wip</c> on demand.
    | Managed = 1
    /// A folder in <c>workshop_wip</c> that the manager did not put there.
    | LocalWip = 2
    /// A loose-file pack installed over <c>media_soviet</c>.
    | LoosePack = 3

/// How an enabled mod is placed into the game's <c>workshop_wip</c> folder.
type DeployMode =
    /// A directory junction (Windows) or symbolic link pointing at the library copy.
    | Link = 0
    /// A full copy of the library folder.
    | Copy = 1

/// What to do with <c>$OWNER_ID</c> when a mod is deployed.
type OwnerIdPolicy =
    /// Leave the author's id untouched.
    | Keep = 0
    /// Replace it with the SteamID of the most recent local Steam user, when one is found.
    | LocalSteamUser = 1
    /// Replace it with a value chosen by the user.
    | Custom = 2

/// How serious a detected problem is.
type Severity =
    /// Worth knowing, nothing is broken.
    | Info = 0
    /// Likely to cause missing content or odd behaviour in game.
    | Warning = 1
    /// The mod or save will not work as it is.
    | Error = 2

/// A detected copy of the game and the folders the manager works with.
type GameInstall =
    { /// Store the copy was found through.
      Platform: StorePlatform
      /// Folder containing the game executable.
      RootPath: string
      /// The <c>media_soviet</c> folder.
      MediaPath: string
      /// The <c>media_soviet/workshop_wip</c> folder (may not exist yet).
      WorkshopWipPath: string
      /// The <c>media_soviet/save</c> folder (may not exist yet).
      SavePath: string
      /// Steam's Workshop content folder for the game, or an empty string for non-Steam copies.
      SteamWorkshopPath: string
      /// Full path of the game executable.
      ExecutablePath: string
      /// Steam build id, or an empty string when unknown.
      BuildId: string }

/// One object (a building, a vehicle, a script…) declared by a mod.
type ModObject =
    { /// The object's name, which is also its sub-folder or script file name.
      Name: string
      /// What kind of object it is.
      Kind: ModCategory
      /// False when the declared folder or file is missing from the mod.
      Present: bool }

/// A problem found while reading a single mod folder.
type ModProblem =
    { /// Stable machine-readable code such as <c>CONFIG_MISSING</c>.
      Code: string
      /// Human-readable explanation.
      Message: string
      /// How serious it is.
      Severity: Severity }

/// A mod found on disk.
type InstalledMod =
    { /// Workshop item id (also the folder name).
      Id: uint64
      /// Display title; falls back to the folder name.
      Title: string
      /// Raw description, in Steam BBCode.
      Description: string
      /// Content category.
      Category: ModCategory
      /// Who owns the files.
      Origin: ModOrigin
      /// The <c>$OWNER_ID</c> written in the mod, or 0.
      OwnerId: uint64
      /// Tag names known for this mod (from the Workshop when available).
      Tags: string[]
      /// Objects the mod declares.
      Objects: ModObject[]
      /// Skin targets as <c>object|material</c> pairs.
      SkinTargets: string[]
      /// Folder the mod's files live in.
      Path: string
      /// Total size of the mod's files in bytes.
      SizeBytes: int64
      /// Number of files in the mod.
      FileCount: int
      /// Newest file modification time in the mod.
      UpdatedUtc: DateTimeOffset
      /// True when the game will load the mod at next start.
      Enabled: bool
      /// True when the mod ships native or managed DLLs.
      HasPluginDll: bool
      /// Full path to <c>previewimage.png</c>, or an empty string.
      PreviewPath: string
      /// Problems found while scanning the folder.
      Problems: ModProblem[] }

/// Metadata of a Steam Workshop item.
type WorkshopItem =
    { /// Published file id.
      Id: uint64
      /// Item title.
      Title: string
      /// Description in Steam BBCode.
      Description: string
      /// Content category derived from the item's tags.
      Category: ModCategory
      /// All Steam tags on the item.
      Tags: string[]
      /// SteamID64 of the author.
      AuthorId: uint64
      /// Author display name, or an empty string when unknown.
      AuthorName: string
      /// URL of the preview image, or an empty string.
      PreviewUrl: string
      /// Download size in bytes.
      FileSizeBytes: int64
      /// Current subscriber count.
      Subscriptions: int64
      /// Lifetime favourites.
      Favorites: int64
      /// Lifetime page views.
      Views: int64
      /// Rating between 0 and 1, or 0 when Steam does not report one.
      Score: float
      /// When the item was first published.
      CreatedUtc: DateTimeOffset
      /// When the item's files last changed.
      UpdatedUtc: DateTimeOffset
      /// Ids of items this one requires.
      RequiredItems: uint64[]
      /// Names of DLC the item requires.
      RequiredDlc: string[] }

/// A named set of mods that should be enabled together.
type Profile =
    { /// Unique display name.
      Name: string
      /// Free-text note.
      Description: string
      /// Ids of the managed mods the profile enables.
      EnabledMods: uint64[]
      /// When the profile was created.
      CreatedUtc: DateTimeOffset
      /// When the profile was last changed.
      ModifiedUtc: DateTimeOffset }

/// Constants identifying the game on each store.
[<RequireQualifiedAccess>]
module GameIds =
    /// Steam application id.
    [<Literal>]
    let SteamAppId = 784150u

    /// GOG product id.
    [<Literal>]
    let GogProductId = "1860281269"

    /// File name of the 64-bit game executable.
    [<Literal>]
    let ExecutableName = "SOVIET64.exe"

    /// Name of the game's data folder.
    [<Literal>]
    let MediaFolderName = "media_soviet"

    /// Name of the folder (inside the data folder) the game scans for local mods.
    [<Literal>]
    let WorkshopWipFolderName = "workshop_wip"

    /// File every Workshop item carries at its root.
    [<Literal>]
    let WorkshopConfigFileName = "workshopconfig.ini"

    /// Fixed file name of a mod's preview image.
    [<Literal>]
    let PreviewFileName = "previewimage.png"

/// Names, tokens and tags for <see cref="T:Wrsr.ModManager.Core.ModCategory"/>.
[<RequireQualifiedAccess>]
module ModCategory =

    let private table =
        [| ModCategory.Building, "WORKSHOP_ITEMTYPE_BUILDING", "Building", "Building", "building"
           ModCategory.Vehicle, "WORKSHOP_ITEMTYPE_VEHICLE", "Vehicle", "Vehicle", "vehicle"
           ModCategory.Landscape, "WORKSHOP_ITEMTYPE_LANDSCAPE", "Map", "Landscape", "map"
           ModCategory.BuildingSkin, "WORKSHOP_ITEMTYPE_BUILDINGSKIN", "Building skin", "Building skin", "building-skin"
           ModCategory.VehicleSkin, "WORKSHOP_ITEMTYPE_VEHICLESKIN", "Vehicle skin", "Vehicle skin", "vehicle-skin"
           ModCategory.Script, "WORKSHOP_ITEMTYPE_SCRIPT", "Script", "Script", "script"
           ModCategory.Text, "WORKSHOP_ITEMTYPE_TEXT", "Text & translation", "Text modification", "text"
           ModCategory.BuildingEditorElement,
           "WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT",
           "Building editor element",
           "Building editor element",
           "editor-element"
           ModCategory.LoosePack, "", "Loose-file pack", "", "loose"
           ModCategory.Unknown, "", "Unknown", "", "unknown" |]

    let private row (category: ModCategory) =
        table
        |> Array.tryFind (fun (c, _, _, _, _) -> c = category)
        |> Option.defaultValue (ModCategory.Unknown, "", "Unknown", "", "unknown")

    /// Every category, in display order.
    [<CompiledName("All")>]
    let all: ModCategory[] = table |> Array.map (fun (c, _, _, _, _) -> c)

    /// The eight categories that exist on the Steam Workshop.
    [<CompiledName("WorkshopCategories")>]
    let workshopCategories: ModCategory[] =
        table |> Array.filter (fun (_, token, _, _, _) -> token <> "") |> Array.map (fun (c, _, _, _, _) -> c)

    /// The <c>$ITEM_TYPE</c> token for a category, or an empty string when it has none.
    [<CompiledName("Token")>]
    let token (category: ModCategory) : string =
        let (_, t, _, _, _) = row category
        t

    /// Name shown to users.
    [<CompiledName("DisplayName")>]
    let displayName (category: ModCategory) : string =
        let (_, _, n, _, _) = row category
        n

    /// The Steam Workshop "Categories" tag for a category, or an empty string.
    [<CompiledName("SteamTag")>]
    let steamTag (category: ModCategory) : string =
        let (_, _, _, t, _) = row category
        t

    /// Short name used in search queries (<c>type:building-skin</c>) and on the command line.
    [<CompiledName("Slug")>]
    let slug (category: ModCategory) : string =
        let (_, _, _, _, s) = row category
        s

    /// Resolves a <c>$ITEM_TYPE</c> token; anything unrecognised is <c>Unknown</c>.
    [<CompiledName("OfToken")>]
    let ofToken (value: string) : ModCategory =
        let v = (if isNull value then "" else value).Trim()

        table
        |> Array.tryFind (fun (_, t, _, _, _) -> t <> "" && String.Equals(t, v, StringComparison.OrdinalIgnoreCase))
        |> Option.map (fun (c, _, _, _, _) -> c)
        |> Option.defaultValue ModCategory.Unknown

    /// Resolves a Steam tag ("Building skin") to a category; <c>Unknown</c> when it is not a category tag.
    [<CompiledName("OfSteamTag")>]
    let ofSteamTag (value: string) : ModCategory =
        let v = (if isNull value then "" else value).Trim()

        table
        |> Array.tryFind (fun (_, _, _, t, _) -> t <> "" && String.Equals(t, v, StringComparison.OrdinalIgnoreCase))
        |> Option.map (fun (c, _, _, _, _) -> c)
        |> Option.defaultValue ModCategory.Unknown

    let private aliases =
        dict
            [ "buildings", ModCategory.Building
              "vehicles", ModCategory.Vehicle
              "landscape", ModCategory.Landscape
              "landscapes", ModCategory.Landscape
              "maps", ModCategory.Landscape
              "buildingskin", ModCategory.BuildingSkin
              "building_skin", ModCategory.BuildingSkin
              "bskin", ModCategory.BuildingSkin
              "vehicleskin", ModCategory.VehicleSkin
              "vehicle_skin", ModCategory.VehicleSkin
              "vskin", ModCategory.VehicleSkin
              "livery", ModCategory.VehicleSkin
              "scripts", ModCategory.Script
              "plugin", ModCategory.Script
              "translation", ModCategory.Text
              "texts", ModCategory.Text
              "editor", ModCategory.BuildingEditorElement
              "editorelement", ModCategory.BuildingEditorElement
              "element", ModCategory.BuildingEditorElement
              "pack", ModCategory.LoosePack
              "loosepack", ModCategory.LoosePack ]

    /// Resolves a query slug or one of its aliases (<c>maps</c>, <c>livery</c>…).
    /// Returns false when the text names no category.
    [<CompiledName("TryOfSlug")>]
    let tryOfSlug (value: string, [<System.Runtime.InteropServices.Out>] category: byref<ModCategory>) : bool =
        let v = (if isNull value then "" else value).Trim().ToLowerInvariant()

        match table |> Array.tryFind (fun (_, _, _, _, s) -> s = v) with
        | Some(c, _, _, _, _) ->
            category <- c
            true
        | None ->
            match aliases.TryGetValue v with
            | true, c ->
                category <- c
                true
            | _ ->
                category <- ModCategory.Unknown
                false

/// The Steam Workshop tag vocabulary the game uses.
[<RequireQualifiedAccess>]
module WorkshopTags =

    /// Sub-tags that describe vehicles.
    [<CompiledName("VehicleKinds")>]
    let vehicleKinds: string[] =
        [| "Bus"
           "Trolleybus"
           "Personal car"
           "Cargo road vehicle"
           "Service road vehicle"
           "Mechanism"
           "Electric locomotive"
           "Diesel locomotive"
           "Passenger wagon"
           "Cargo wagon"
           "Trainset"
           "Track builder"
           "Tram"
           "Cableway car"
           "Container"
           "Ship"
           "Airplane"
           "Helicopter" |]

    /// Sub-tags that describe buildings.
    [<CompiledName("BuildingKinds")>]
    let buildingKinds: string[] =
        [| "Residential"
           "Passenger station"
           "Cargo station"
           "Storage"
           "Mine"
           "Factory"
           "Industrial facility"
           "Construction"
           "Citizen facility"
           "Tourism"
           "Education"
           "Decoration"
           "Depot"
           "Refueling"
           "Made in editor" |]

    /// The category tags, one per Workshop category.
    [<CompiledName("Categories")>]
    let categories: string[] =
        ModCategory.workshopCategories |> Array.map ModCategory.steamTag

    /// Derives the category from an item's tags; <c>Unknown</c> when no category tag is present.
    [<CompiledName("CategoryOf")>]
    let categoryOf (tags: seq<string>) : ModCategory =
        tags
        |> Seq.map ModCategory.ofSteamTag
        |> Seq.tryFind (fun c -> c <> ModCategory.Unknown)
        |> Option.defaultValue ModCategory.Unknown

    /// Tags other than the category tag itself.
    [<CompiledName("SubTags")>]
    let subTags (tags: seq<string>) : string[] =
        tags |> Seq.filter (fun t -> ModCategory.ofSteamTag t = ModCategory.Unknown) |> Seq.toArray

/// Helpers for editing profiles.
[<RequireQualifiedAccess>]
module Profile =

    /// A new, empty profile.
    [<CompiledName("Create")>]
    let create (name: string) (description: string) (now: DateTimeOffset) : Profile =
        { Name = name
          Description = (if isNull description then "" else description)
          EnabledMods = [||]
          CreatedUtc = now
          ModifiedUtc = now }

    /// The profile with a mod switched on or off.
    [<CompiledName("SetEnabled")>]
    let setEnabled (profile: Profile) (modId: uint64) (enabled: bool) (now: DateTimeOffset) : Profile =
        let without = profile.EnabledMods |> Array.filter (fun id -> id <> modId)

        { profile with
            EnabledMods = (if enabled then Array.append without [| modId |] else without) |> Array.sort
            ModifiedUtc = now }

    /// The profile with exactly the given mods enabled.
    [<CompiledName("WithMods")>]
    let withMods (profile: Profile) (mods: seq<uint64>) (now: DateTimeOffset) : Profile =
        { profile with
            EnabledMods = mods |> Seq.distinct |> Seq.sort |> Seq.toArray
            ModifiedUtc = now }
