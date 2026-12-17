module Wrsr.ModManager.Core.Tests.VdfTests

open Xunit
open Wrsr.ModManager.Core

let libraryFoldersNew =
    """
"libraryfolders"
{
	"0"
	{
		"path"		"C:\\Program Files (x86)\\Steam"
		"label"		""
		"contentid"		"123"
		"apps"
		{
			"228980"		"367534337"
		}
	}
	"1"
	{
		"path"		"D:\\SteamLibrary"
		"apps"
		{
			"784150"		"9133257728"
		}
	}
}
"""

[<Fact>]
let ``reads library paths from the current layout`` () =
    Assert.Equal<string[]>(
        [| @"C:\Program Files (x86)\Steam"; @"D:\SteamLibrary" |],
        SteamFiles.libraryPaths libraryFoldersNew
    )

[<Fact>]
let ``reads library paths from the legacy layout`` () =
    let legacy =
        "\"LibraryFolders\"\n{\n\t\"TimeNextStatsReport\"\t\"1\"\n\t\"ContentStatsID\"\t\"2\"\n\t\"1\"\t\"E:\\\\Games\\\\Steam\"\n}\n"

    Assert.Equal<string[]>([| @"E:\Games\Steam" |], SteamFiles.libraryPaths legacy)

[<Fact>]
let ``reads an app manifest`` () =
    let acf =
        "\"AppState\"\n{\n\t\"appid\"\t\t\"784150\"\n\t\"name\"\t\t\"Workers & Resources: Soviet Republic\"\n\t\"installdir\"\t\t\"SovietRepublic\"\n\t\"buildid\"\t\t\"16843211\"\n\t\"InstalledDepots\"\n\t{\n\t\t\"784151\" { \"manifest\" \"1\" }\n\t}\n}\n"

    let mutable manifest = Unchecked.defaultof<SteamAppManifest>
    Assert.True(SteamFiles.tryReadAppManifest (acf, &manifest))
    Assert.Equal(784150u, manifest.AppId)
    Assert.Equal("SovietRepublic", manifest.InstallDir)
    Assert.Equal("16843211", manifest.BuildId)
    Assert.False(SteamFiles.tryReadAppManifest ("garbage", &manifest))

[<Fact>]
let ``reads installed workshop items`` () =
    let acf =
        """
"AppWorkshop"
{
	"appid"		"784150"
	"WorkshopItemsInstalled"
	{
		"3814373926"
		{
			"size"		"1048576"
			"timeupdated"		"1764547200"
			"manifest"		"55"
		}
		"1802735632" { "size" "10" "timeupdated" "1600000000" }
	}
	"WorkshopItemDetails" { "3814373926" { "timetouched" "1" } }
}
"""

    let items = SteamFiles.workshopItems acf
    Assert.Equal(2, items.Length)
    Assert.Equal(3814373926UL, items[0].Id)
    Assert.Equal(1048576L, items[0].SizeBytes)
    Assert.Equal(1764547200L, items[0].TimeUpdated.ToUnixTimeSeconds())
    Assert.Empty(SteamFiles.workshopItems "")

[<Fact>]
let ``finds the most recent Steam user`` () =
    let vdf =
        "\"users\"\n{\n\t\"76561198000000001\"\n\t{\n\t\t\"AccountName\"\t\"a\"\n\t\t\"MostRecent\"\t\"0\"\n\t}\n\t\"76561198000000002\"\n\t{\n\t\t\"MostRecent\"\t\"1\"\n\t}\n}\n"

    Assert.Equal(76561198000000002UL, SteamFiles.mostRecentUser vdf)
    Assert.Equal(0UL, SteamFiles.mostRecentUser "")

[<Fact>]
let ``skips comments and survives malformed input`` () =
    let root = Vdf.parse "// comment\n\"a\" { \"b\" \"c\" // trailing\n } } } \"dangling\""
    Assert.Equal("c", Vdf.tryPath [ "a" ] root |> Option.map (Vdf.childValue "b") |> Option.defaultValue "")
