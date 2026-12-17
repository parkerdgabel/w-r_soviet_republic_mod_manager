namespace Wrsr.ModManager.Core.Search

open System
open Wrsr.ModManager.Core

/// One searchable mod: an installed mod, a Workshop item, or both merged into one entry.
type SearchDoc =
    { /// Workshop item id.
      Id: uint64
      /// Title.
      Title: string
      /// Author display name (may be empty).
      Author: string
      /// Description as plain text.
      Description: string
      /// Tag names.
      Tags: string[]
      /// Content category.
      Category: ModCategory
      /// Who owns the files; only meaningful when <c>Installed</c> is true.
      Origin: ModOrigin
      /// Present on disk.
      Installed: bool
      /// Will be loaded by the game.
      Enabled: bool
      /// A newer version exists on the Workshop.
      Outdated: bool
      /// Requires items that are not installed and enabled.
      MissingDependencies: bool
      /// Ships DLL plugins.
      HasPlugin: bool
      /// The scan found problems with the files.
      HasProblems: bool
      /// True when Workshop metadata is known for the item.
      InWorkshop: bool
      /// Size in bytes (on disk when installed, download size otherwise).
      SizeBytes: int64
      /// Last update time.
      UpdatedUtc: DateTimeOffset
      /// First publication time (unknown for purely local mods).
      CreatedUtc: DateTimeOffset
      /// Subscriber count.
      Subscriptions: int64
      /// Rating between 0 and 1.
      Score: float
      /// Names of required DLC.
      RequiredDlc: string[]
      /// URL or path of a preview image, or an empty string.
      Preview: string }

/// Builds search documents from the domain types.
[<RequireQualifiedAccess>]
module SearchDoc =

    /// A document for a mod that is only known from disk.
    [<CompiledName("OfInstalled")>]
    let ofInstalled (m: InstalledMod) : SearchDoc =
        { Id = m.Id
          Title = m.Title
          Author = ""
          Description = BBCode.toPlainText m.Description
          Tags = m.Tags
          Category = m.Category
          Origin = m.Origin
          Installed = true
          Enabled = m.Enabled
          Outdated = false
          MissingDependencies = false
          HasPlugin = m.HasPluginDll
          HasProblems = m.Problems |> Array.exists (fun p -> p.Severity <> Severity.Info)
          InWorkshop = false
          SizeBytes = m.SizeBytes
          UpdatedUtc = m.UpdatedUtc
          CreatedUtc = DateTimeOffset.MinValue
          Subscriptions = 0L
          Score = 0.0
          RequiredDlc = [||]
          Preview = m.PreviewPath }

    /// A document for a Workshop item that is not installed.
    [<CompiledName("OfWorkshop")>]
    let ofWorkshop (w: WorkshopItem) : SearchDoc =
        { Id = w.Id
          Title = w.Title
          Author = w.AuthorName
          Description = BBCode.toPlainText w.Description
          Tags = w.Tags
          Category = w.Category
          Origin = ModOrigin.SteamSubscribed
          Installed = false
          Enabled = false
          Outdated = false
          MissingDependencies = false
          HasPlugin = false
          HasProblems = false
          InWorkshop = true
          SizeBytes = w.FileSizeBytes
          UpdatedUtc = w.UpdatedUtc
          CreatedUtc = w.CreatedUtc
          Subscriptions = w.Subscriptions
          Score = w.Score
          RequiredDlc = w.RequiredDlc
          Preview = w.PreviewUrl }

    /// A document for an installed mod enriched with its Workshop metadata.
    /// <paramref name="outdated"/> and <paramref name="missingDependencies"/> are decided by the
    /// caller, which knows the installed version and the rest of the library.
    [<CompiledName("OfBoth")>]
    let ofBoth (m: InstalledMod) (w: WorkshopItem) (outdated: bool) (missingDependencies: bool) : SearchDoc =
        let local = ofInstalled m

        { local with
            Title = (if String.IsNullOrWhiteSpace w.Title then local.Title else w.Title)
            Author = w.AuthorName
            Description = (if local.Description = "" then BBCode.toPlainText w.Description else local.Description)
            Tags = Array.append m.Tags w.Tags |> Array.distinct
            Category = (if m.Category = ModCategory.Unknown then w.Category else m.Category)
            Outdated = outdated
            MissingDependencies = missingDependencies
            InWorkshop = true
            CreatedUtc = w.CreatedUtc
            Subscriptions = w.Subscriptions
            Score = w.Score
            RequiredDlc = w.RequiredDlc
            Preview = (if local.Preview = "" then w.PreviewUrl else local.Preview) }

    /// The same document with a different update time. Used to show the Workshop version of an
    /// installed mod instead of the time its files were written to disk.
    [<CompiledName("WithUpdated")>]
    let withUpdated (doc: SearchDoc) (updatedUtc: DateTimeOffset) : SearchDoc = { doc with UpdatedUtc = updatedUtc }

    /// The slug used for an origin in queries (<c>origin:managed</c>).
    [<CompiledName("OriginSlug")>]
    let originSlug (origin: ModOrigin) : string =
        match origin with
        | ModOrigin.SteamSubscribed -> "steam"
        | ModOrigin.Managed -> "managed"
        | ModOrigin.LocalWip -> "local"
        | ModOrigin.LoosePack -> "pack"
        | _ -> "unknown"

    /// The name shown for an origin.
    [<CompiledName("OriginDisplayName")>]
    let originDisplayName (origin: ModOrigin) : string =
        match origin with
        | ModOrigin.SteamSubscribed -> "Steam subscription"
        | ModOrigin.Managed -> "Managed"
        | ModOrigin.LocalWip -> "Local folder"
        | ModOrigin.LoosePack -> "Loose-file pack"
        | _ -> "Unknown"
