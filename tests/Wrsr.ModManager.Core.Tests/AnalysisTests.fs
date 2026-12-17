module Wrsr.ModManager.Core.Tests.AnalysisTests

open System
open System.Collections.Generic
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Tests.Samples

let private noVersions = Dictionary<uint64, DateTimeOffset>() :> IReadOnlyDictionary<_, _>

let private input (mods: InstalledMod list) (items: WorkshopItem list) : AnalysisInput =
    { InstallPath = @"C:\Games\SovietRepublic"
      Mods = Array.ofList mods
      Workshop = Array.ofList items
      InstalledVersions = noVersions
      Saves = [||] }

let private codes (issues: Issue[]) = issues |> Array.map (fun i -> i.Code) |> List.ofArray

let private building id enabled = installed id $"Mod {id}" ModCategory.Building ModOrigin.Managed enabled

[<Fact>]
let ``a healthy setup has no issues`` () =
    Assert.Empty(Analysis.run (input [ building 1UL true; building 2UL true ] [ workshop 1UL "One" ModCategory.Building [] [ 2UL ] ]))

[<Fact>]
let ``missing and disabled requirements are found`` () =
    let mods = [ building 1UL true; building 3UL false ]
    let items = [ workshop 1UL "One" ModCategory.Building [] [ 2UL; 3UL ] ]
    let gap = Assert.Single(Analysis.dependencyGaps (Array.ofList mods) (Array.ofList items))
    Assert.Equal<uint64[]>([| 2UL |], gap.Missing)
    Assert.Equal<uint64[]>([| 3UL |], gap.Disabled)

    let issues = Analysis.run (input mods items)
    Assert.Equal<string list>([ "MISSING_DEPENDENCY"; "DISABLED_DEPENDENCY" ], codes issues)
    Assert.Equal(Severity.Error, issues[0].Severity)
    Assert.Equal<uint64[]>([| 1UL; 2UL |], issues[0].ModIds)

[<Fact>]
let ``requirements of a disabled mod are not reported`` () =
    Assert.Empty(Analysis.run (input [ building 1UL false ] [ workshop 1UL "One" ModCategory.Building [] [ 2UL ] ]))

[<Fact>]
let ``an item active twice is an error`` () =
    let steam = installed 5UL "Twice" ModCategory.Vehicle ModOrigin.SteamSubscribed true
    let issues = Analysis.run (input [ steam; { steam with Origin = ModOrigin.Managed } ] [])
    Assert.Equal<string list>([ "DUPLICATE" ], codes issues)
    // A disabled managed copy next to a subscription is fine.
    Assert.Empty(Analysis.run (input [ steam; { steam with Origin = ModOrigin.Managed; Enabled = false } ] []))

[<Fact>]
let ``updates are detected from the installed version`` () =
    let versions = Dictionary<uint64, DateTimeOffset>()
    versions[1UL] <- utc 2026 1 1
    versions[2UL] <- utc 2026 6 1
    let items = [| workshop 1UL "Old" ModCategory.Building [] []; workshop 2UL "Current" ModCategory.Building [] []; workshop 3UL "Not installed" ModCategory.Building [] [] |]
    Assert.Equal<uint64[]>([| 1UL |], Analysis.outdated items versions)

    let issues =
        Analysis.run
            { input [ building 1UL true; building 2UL true ] (List.ofArray items) with
                InstalledVersions = versions }

    Assert.Equal<string list>([ "OUTDATED" ], codes issues)
    Assert.Equal(Severity.Info, issues[0].Severity)

[<Fact>]
let ``plugins, broken files and unusual install paths are flagged`` () =
    let plugin = { building 1UL true with HasPluginDll = true }

    let broken =
        { building 2UL true with
            Problems =
                [| { Code = "OBJECT_MISSING"
                     Message = "x"
                     Severity = Severity.Warning } |] }

    let issues =
        Analysis.run
            { input [ plugin; broken ] [] with
                InstallPath = @"D:\Игры\SovietRepublic" }

    Assert.Equal<Set<string>>(Set.ofList [ "NON_ASCII_PATH"; "OBJECT_MISSING"; "PLUGIN_DLL" ], Set.ofList (codes issues))
    // Most serious first.
    Assert.True(issues |> Array.pairwise |> Array.forall (fun (a, b) -> a.Severity >= b.Severity))

[<Fact>]
let ``saves are checked against installed and enabled mods`` () =
    let save: SaveSummary =
        { Name = "republic"
          Path = "/saves/republic"
          SavedUtc = now
          RequiredMods = [| 1UL; 2UL; 3UL |]
          References = [||]
          OriginalMapId = 0UL }

    let issues =
        Analysis.run
            { input [ building 1UL true; building 2UL false ] [] with
                Saves = [| save |] }

    Assert.Equal<string list>([ "SAVE_MISSING_MODS"; "SAVE_DISABLED_MODS" ], codes issues)
    Assert.Equal<uint64[]>([| 3UL |], issues[0].ModIds)
    Assert.Equal<uint64[]>([| 2UL |], issues[1].ModIds)

[<Fact>]
let ``dependency closure orders requirements first and survives cycles`` () =
    let items =
        [ workshop 1UL "A" ModCategory.Building [] [ 2UL ]
          workshop 2UL "B" ModCategory.Building [] [ 3UL; 9UL ]
          workshop 3UL "C" ModCategory.Building [] [ 1UL ] ]

    Assert.Equal<uint64[]>([| 3UL; 9UL; 2UL; 1UL |], Analysis.dependencyClosure items [ 1UL ])
    Assert.Equal<uint64[]>([| 7UL |], Analysis.dependencyClosure items [ 7UL; 7UL ])
