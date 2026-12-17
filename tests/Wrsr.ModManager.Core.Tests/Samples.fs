/// Shared sample data for the tests.
module Wrsr.ModManager.Core.Tests.Samples

open System
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Search

/// A real-world shaped workshopconfig.ini (CRLF line endings, blank lines, multi-line BBCode).
let tramDepotConfig =
    String.concat
        "\r\n"
        [ "$ITEM_ID 3814373926"
          ""
          "$OWNER_ID 76561198165729857"
          ""
          "$ITEM_TYPE WORKSHOP_ITEMTYPE_BUILDING"
          ""
          "$VISIBILITY 2"
          "$TAGS 13"
          ""
          "$OBJECT_BUILDING tramdo_small"
          "$OBJECT_BUILDING tramdo_large"
          ""
          "$ITEM_NAME \"Tram Distribution Office [1.2.0.9]\""
          ""
          "$ITEM_DESC \"[h1]Tram Distribution Office[/h1]"
          "Sends trams where they are needed."
          "[list][*]Small variant[*]Large variant[/list]\""
          "$END"
          "" ]

let utc (y: int) (m: int) (d: int) = DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero)

let now = utc 2026 12 17

let installed (id: uint64) (title: string) (category: ModCategory) (origin: ModOrigin) (enabled: bool) : InstalledMod =
    { Id = id
      Title = title
      Description = ""
      Category = category
      Origin = origin
      OwnerId = 0UL
      Tags = [||]
      Objects = [||]
      SkinTargets = [||]
      Path = $"/mods/{id}"
      SizeBytes = 1000L
      FileCount = 3
      UpdatedUtc = utc 2026 1 1
      Enabled = enabled
      HasPluginDll = false
      PreviewPath = ""
      Problems = [||] }

let workshop (id: uint64) (title: string) (category: ModCategory) (tags: string list) (required: uint64 list) : WorkshopItem =
    { Id = id
      Title = title
      Description = ""
      Category = category
      Tags = Array.ofList (ModCategory.steamTag category :: tags)
      AuthorId = 1UL
      AuthorName = "Author"
      PreviewUrl = ""
      FileSizeBytes = 5000L
      Subscriptions = 100L
      Favorites = 0L
      Views = 0L
      Score = 0.5
      CreatedUtc = utc 2025 1 1
      UpdatedUtc = utc 2026 6 1
      RequiredItems = Array.ofList required
      RequiredDlc = [||] }

let doc (id: uint64) (title: string) (category: ModCategory) : SearchDoc =
    { Id = id
      Title = title
      Author = ""
      Description = ""
      Tags = [| ModCategory.steamTag category |]
      Category = category
      Origin = ModOrigin.Managed
      Installed = false
      Enabled = false
      Outdated = false
      MissingDependencies = false
      HasPlugin = false
      HasProblems = false
      InWorkshop = true
      SizeBytes = 1000L
      UpdatedUtc = utc 2026 1 1
      CreatedUtc = utc 2025 1 1
      Subscriptions = 0L
      Score = 0.0
      RequiredDlc = [||]
      Preview = "" }

/// A small catalogue with enough variety to exercise ranking, filters and facets.
let catalogue: SearchDoc[] =
    [| { doc 1UL "Tram Distribution Office" ModCategory.Building with
           Tags = [| "Building"; "Depot" |]
           Author = "Tramwayman"
           Description = "Sends trams where they are needed."
           Subscriptions = 5000L
           Installed = true
           Enabled = true }
       { doc 2UL "ZiL-130 flatbed truck" ModCategory.Vehicle with
           Tags = [| "Vehicle"; "Cargo road vehicle" |]
           Author = "Ivan"
           Description = "A classic Soviet truck."
           Subscriptions = 12000L
           SizeBytes = 80L * 1048576L
           UpdatedUtc = utc 2026 11 20 }
       { doc 3UL "ЗИЛ-131 военный" ModCategory.Vehicle with
           Tags = [| "Vehicle"; "Cargo road vehicle" |]
           Author = "Иван"
           Subscriptions = 300L }
       { doc 4UL "Electric locomotive ChS2" ModCategory.Vehicle with
           Tags = [| "Vehicle"; "Electric locomotive" |]
           Author = "Railfan"
           Description = "Passenger locomotive built by Škoda."
           Subscriptions = 8000L
           RequiredDlc = [| "Biomes" |] }
       { doc 5UL "Tram depot small" ModCategory.Building with
           Tags = [| "Building"; "Depot" |]
           Author = "Railfan"
           Subscriptions = 900L
           Installed = true
           Enabled = false
           Outdated = true }
       { doc 6UL "ZiL-130 red skin" ModCategory.VehicleSkin with
           Tags = [| "Vehicle skin" |]
           Author = "Ivan"
           Subscriptions = 150L }
       { doc 7UL "Siberia 1960 map" ModCategory.Landscape with
           Tags = [| "Landscape" |]
           Author = "Mapper"
           Description = "A huge map with a river and a depot town."
           Subscriptions = 20000L
           UpdatedUtc = utc 2024 5 1 }
       { doc 8UL "Refinery complex" ModCategory.Building with
           Tags = [| "Building"; "Industrial facility" |]
           Author = "Tramwayman"
           Subscriptions = 40L
           Installed = true
           Enabled = true
           Origin = ModOrigin.SteamSubscribed } |]

let index = SearchIndex(catalogue)

let search (raw: string) = index.Search(raw, now, 0, 50)

let ids (results: SearchResults) = results.Hits |> Array.map (fun h -> h.Doc.Id) |> List.ofArray
