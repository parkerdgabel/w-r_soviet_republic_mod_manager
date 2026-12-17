module Wrsr.ModManager.Core.Tests.ModScanTests

open System
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Tests

let private file (path: string) (size: int64) : ModFileEntry =
    { RelativePath = path
      SizeBytes = size
      ModifiedUtc = Samples.utc 2026 3 1 }

let private snapshot (folder: string) (config: string) (files: ModFileEntry list) : ModFolderSnapshot =
    { FolderName = folder
      Path = "/game/media_soviet/workshop_wip/" + folder
      Files = Array.ofList files
      ConfigText = config }

let private codes (m: InstalledMod) = m.Problems |> Array.map (fun p -> p.Code) |> List.ofArray

[<Fact>]
let ``classifies a complete building mod`` () =
    let m =
        ModScan.classify
            (snapshot
                "3814373926"
                Samples.tramDepotConfig
                [ file "workshopconfig.ini" 400L
                  file "previewimage.png" 90000L
                  file "tramdo_small/building.ini" 100L
                  file "tramdo_small\\model.nmf" 5000L
                  file "tramdo_large/building.ini" 100L ])
            ModOrigin.Managed
            true

    Assert.Equal(3814373926UL, m.Id)
    Assert.Equal("Tram Distribution Office [1.2.0.9]", m.Title)
    Assert.Equal(ModCategory.Building, m.Category)
    Assert.Equal(76561198165729857UL, m.OwnerId)
    Assert.Equal(95600L, m.SizeBytes)
    Assert.Equal(5, m.FileCount)
    Assert.True m.Enabled
    Assert.False m.HasPluginDll
    Assert.EndsWith("previewimage.png", m.PreviewPath)
    Assert.All(m.Objects, (fun o -> Assert.True o.Present))
    Assert.Empty m.Problems

[<Fact>]
let ``reports declared objects that are missing`` () =
    let m =
        ModScan.classify
            (snapshot "3814373926" Samples.tramDepotConfig [ file "workshopconfig.ini" 1L; file "tramdo_small/building.ini" 1L ])
            ModOrigin.Managed
            false

    Assert.Equal<string list>([ "OBJECT_MISSING" ], codes m)
    Assert.False (m.Objects |> Array.find (fun o -> o.Name = "tramdo_large")).Present

[<Fact>]
let ``a folder without a config is still listed, with a guessed category`` () =
    let m = ModScan.classify (snapshot "123" "" [ file "truck/script.ini" 1L ]) ModOrigin.LocalWip true
    Assert.Equal(123UL, m.Id)
    Assert.Equal("123", m.Title)
    Assert.Equal(ModCategory.Vehicle, m.Category)
    Assert.Contains("CONFIG_MISSING", codes m)

[<Fact>]
let ``the folder name wins over the id in the config`` () =
    let m =
        ModScan.classify (snapshot "9100000001" Samples.tramDepotConfig [ file "workshopconfig.ini" 1L ]) ModOrigin.LocalWip true

    Assert.Equal(9100000001UL, m.Id)
    Assert.Contains("ID_MISMATCH", codes m)

[<Fact>]
let ``flags non-numeric folders, empty folders, unknown types and DLLs`` () =
    let empty = ModScan.classify (snapshot "my mod" "" []) ModOrigin.LocalWip true
    Assert.Contains("FOLDER_NOT_NUMERIC", codes empty)
    Assert.Contains("EMPTY", codes empty)
    Assert.Equal(DateTimeOffset.MinValue, empty.UpdatedUtc)

    let plugin =
        ModScan.classify
            (snapshot "5" "$ITEM_ID 5\n$ITEM_TYPE WORKSHOP_ITEMTYPE_FUTURE\n$ITEM_NAME \"P\"" [ file "plugins/Hook.DLL" 1L ])
            ModOrigin.Managed
            true

    Assert.True plugin.HasPluginDll
    Assert.Contains("TYPE_UNKNOWN", codes plugin)

[<Fact>]
let ``scripts are matched to their text files`` () =
    let m =
        ModScan.classify
            (snapshot "7" "$ITEM_ID 7\n$ITEM_TYPE WORKSHOP_ITEMTYPE_SCRIPT\n$OBJECT_SCRIPT cheats \"tip\"\n$ITEM_NAME \"S\"" [ file "cheats.txt" 1L ])
            ModOrigin.Managed
            true

    Assert.True m.Objects[0].Present
    Assert.Equal(ModCategory.Script, m.Objects[0].Kind)
