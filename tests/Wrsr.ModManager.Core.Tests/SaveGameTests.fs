module Wrsr.ModManager.Core.Tests.SaveGameTests

open System.Text
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Tests

/// Builds bytes shaped like a save header: a binary preamble followed by fixed-width, zero-padded ASCII records.
let private header (records: string list) : byte[] =
    let record (text: string) =
        let bytes = Array.zeroCreate<byte> 0x80
        Encoding.ASCII.GetBytes(text).CopyTo(bytes, 0)
        bytes

    Array.concat ((Array.init 0x260 (fun i -> byte (i * 7))) :: (records |> List.map record))

[<Fact>]
let ``finds workshop references in binary data`` () =
    let refs =
        SaveGame.extractReferences (
            header
                [ "workshop_subscribed/3814373926/tramdo_small"
                  "workshop_subscribed/1802735632/zil 130-b"
                  "vanilla_building"
                  "workshop_wip/9100000001/local_thing"
                  "workshop_subscribed/3814373926/tramdo_small" ]
        )

    Assert.Equal(3, refs.Length)
    Assert.Equal({ ModId = 3814373926UL; ObjectName = "tramdo_small" }, refs[0])
    Assert.Equal("zil 130-b", refs[1].ObjectName)
    Assert.Equal(9100000001UL, refs[2].ModId)

[<Fact>]
let ``handles truncated and empty data`` () =
    Assert.Empty(SaveGame.extractReferences null)
    Assert.Empty(SaveGame.extractReferences (Encoding.ASCII.GetBytes "workshop_subscribed/"))
    let cut = SaveGame.extractReferences (Encoding.ASCII.GetBytes "xx workshop_subscribed/55")
    Assert.Equal({ ModId = 55UL; ObjectName = "" }, cut[0])

[<Fact>]
let ``reads the original map from script.ini`` () =
    Assert.Equal(2222UL, SaveGame.originalMapId "$Something 1\r\n$OriginalMapName workshop_subscribed/2222\r\n$End")
    Assert.Equal(0UL, SaveGame.originalMapId "$OriginalMapName media_soviet/maps/default")
    Assert.Equal(0UL, SaveGame.originalMapId null)

[<Fact>]
let ``summarize lists each required mod once, including the map`` () =
    let summary =
        SaveGame.summarize
            "republic1"
            "/saves/republic1"
            Samples.now
            (header [ "workshop_subscribed/30/a"; "workshop_subscribed/10/b"; "workshop_subscribed/30/c" ])
            "$OriginalMapName workshop_subscribed/20"

    Assert.Equal<uint64[]>([| 10UL; 20UL; 30UL |], summary.RequiredMods)
    Assert.Equal(20UL, summary.OriginalMapId)
    Assert.Equal(3, summary.References.Length)
