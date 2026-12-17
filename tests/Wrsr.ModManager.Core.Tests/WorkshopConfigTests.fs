module Wrsr.ModManager.Core.Tests.WorkshopConfigTests

open System.Text
open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Tests

[<Fact>]
let ``parses a typical building config`` () =
    let c = WorkshopConfig.parse Samples.tramDepotConfig
    Assert.Equal(3814373926UL, c.ItemId)
    Assert.Equal(76561198165729857UL, c.OwnerId)
    Assert.Equal(ModCategory.Building, c.Category)
    Assert.Equal(2, c.Visibility)
    Assert.Equal<int[]>([| 13 |], c.TagNumbers)
    Assert.Equal<string[]>([| "tramdo_small"; "tramdo_large" |], c.Buildings)
    Assert.Equal("Tram Distribution Office [1.2.0.9]", c.Name)
    Assert.StartsWith("[h1]Tram Distribution Office[/h1]", c.Description)
    Assert.Contains("[*]Large variant", c.Description)
    Assert.True c.HasEnd
    Assert.Empty c.UnknownTokens

[<Fact>]
let ``parses scripts, vehicles and skins`` () =
    let text =
        "$ITEM_ID 42\n$ITEM_TYPE WORKSHOP_ITEMTYPE_VEHICLESKIN\n$OBJECT_VEHICLE zil130\n$OBJECT_SCRIPT cheats \"Adds money\"\n$TARGET_OBJECT_SKIN zil130 red.mtl\n$TARGET_OBJECT_SKIN zil130 blue.mtl\n$ITEM_NAME \"Skins\"\n"

    let c = WorkshopConfig.parse text
    Assert.Equal(ModCategory.VehicleSkin, c.Category)
    Assert.Equal<string[]>([| "zil130" |], c.Vehicles)
    Assert.Equal("cheats", c.Scripts[0].Name)
    Assert.Equal("Adds money", c.Scripts[0].Tooltip)
    Assert.Equal(2, c.SkinTargets.Length)
    Assert.Equal("blue.mtl", c.SkinTargets[1].Material)
    Assert.False c.HasEnd

[<Theory>]
[<InlineData("WORKSHOP_ITEMTYPE_BUILDING", ModCategory.Building)>]
[<InlineData("WORKSHOP_ITEMTYPE_VEHICLE", ModCategory.Vehicle)>]
[<InlineData("WORKSHOP_ITEMTYPE_LANDSCAPE", ModCategory.Landscape)>]
[<InlineData("WORKSHOP_ITEMTYPE_BUILDINGSKIN", ModCategory.BuildingSkin)>]
[<InlineData("WORKSHOP_ITEMTYPE_VEHICLESKIN", ModCategory.VehicleSkin)>]
[<InlineData("WORKSHOP_ITEMTYPE_SCRIPT", ModCategory.Script)>]
[<InlineData("WORKSHOP_ITEMTYPE_TEXT", ModCategory.Text)>]
[<InlineData("WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT", ModCategory.BuildingEditorElement)>]
[<InlineData("WORKSHOP_ITEMTYPE_SOMETHING_NEW", ModCategory.Unknown)>]
let ``maps every item type the game writes`` (token: string, expected: ModCategory) =
    Assert.Equal(expected, (WorkshopConfig.parse $"$ITEM_TYPE {token}").Category)
    Assert.Equal(expected, ModCategory.ofToken token)

[<Fact>]
let ``tolerates garbage, unknown tokens and null`` () =
    Assert.Equal(WorkshopConfig.empty, WorkshopConfig.parse null)
    let c = WorkshopConfig.parse "stray $FUTURE_TOKEN 1 2 $ITEM_ID notanumber \"unterminated"
    Assert.Equal(0UL, c.ItemId)
    Assert.Equal<string[]>([| "$FUTURE_TOKEN" |], c.UnknownTokens)

[<Fact>]
let ``a dollar word inside the quoted description is not a token`` () =
    let c = WorkshopConfig.parse "$ITEM_DESC \"costs $OWNER_ID 5 rubles\"\n$OWNER_ID 7"
    Assert.Equal(7UL, c.OwnerId)
    Assert.Contains("$OWNER_ID 5", c.Description)

[<Fact>]
let ``setOwnerId changes only the owner value`` () =
    let updated = WorkshopConfig.setOwnerId Samples.tramDepotConfig 123UL
    Assert.Equal(Samples.tramDepotConfig.Replace("76561198165729857", "123"), updated)

[<Fact>]
let ``setOwnerId ignores owner text inside the description`` () =
    let text = "$ITEM_DESC \"$OWNER_ID 5\"\n$OWNER_ID 7\n"
    Assert.Equal("$ITEM_DESC \"$OWNER_ID 5\"\n$OWNER_ID 99\n", WorkshopConfig.setOwnerId text 99UL)

[<Fact>]
let ``setOwnerId adds the token when it is missing`` () =
    let updated = WorkshopConfig.setOwnerId "$ITEM_ID 42\r\n$ITEM_NAME \"x\"\r\n" 5UL
    Assert.Equal("$ITEM_ID 42\r\n$OWNER_ID 5\r\n$ITEM_NAME \"x\"\r\n", updated)
    Assert.Equal(5UL, (WorkshopConfig.parse (WorkshopConfig.setOwnerId "" 5UL)).OwnerId)

[<Property>]
let ``setOwnerId always yields a config with that owner and nothing else changed`` (owner: uint64) =
    let before = WorkshopConfig.parse Samples.tramDepotConfig
    let after = WorkshopConfig.parse (WorkshopConfig.setOwnerId Samples.tramDepotConfig owner)
    after = { before with OwnerId = owner }

[<Fact>]
let ``decodes UTF-8 with and without BOM and falls back to Windows-1251`` () =
    let text = "$ITEM_NAME \"Трамвайное депо\""
    let utf8 = WorkshopConfig.decode (Encoding.UTF8.GetBytes text)
    Assert.Equal(text, utf8.Text)
    Assert.Equal(TextEncodingKind.Utf8, utf8.Encoding)

    let bom = WorkshopConfig.decode (Array.append [| 0xEFuy; 0xBBuy; 0xBFuy |] (Encoding.UTF8.GetBytes text))
    Assert.Equal(text, bom.Text)
    Assert.Equal(TextEncodingKind.Utf8Bom, bom.Encoding)

    let legacyBytes = WorkshopConfig.encode text TextEncodingKind.Windows1251
    let legacy = WorkshopConfig.decode legacyBytes
    Assert.Equal(text, legacy.Text)
    Assert.Equal(TextEncodingKind.Windows1251, legacy.Encoding)

[<Fact>]
let ``encode reproduces the original bytes`` () =
    for kind in [ TextEncodingKind.Utf8; TextEncodingKind.Utf8Bom; TextEncodingKind.Windows1251 ] do
        let bytes = WorkshopConfig.encode "$ITEM_NAME \"Депо\"\r\n" kind
        let decoded = WorkshopConfig.decode bytes
        Assert.Equal<byte[]>(bytes, WorkshopConfig.encode decoded.Text decoded.Encoding)

[<Fact>]
let ``render produces a config that parses back to the same values`` () =
    let original = WorkshopConfig.parse Samples.tramDepotConfig
    Assert.Equal(original, WorkshopConfig.parse (WorkshopConfig.render original))
