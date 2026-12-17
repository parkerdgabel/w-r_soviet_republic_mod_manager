namespace Wrsr.ModManager.Core

open System
open System.Collections.Generic

/// What currently occupies a folder in <c>workshop_wip</c>.
type DeployedKind =
    /// A link created by the manager, pointing into its library.
    | Link = 0
    /// A copy created by the manager (carries the manager's marker file).
    | Copy = 1
    /// A folder the manager did not create; it is never modified or removed.
    | Foreign = 2

/// One folder found in <c>workshop_wip</c>.
type DeployedEntry =
    { /// The folder's numeric name.
      ModId: uint64
      /// Who put it there, and how.
      Kind: DeployedKind }

/// A single change to the game's <c>workshop_wip</c> folder.
[<RequireQualifiedAccess>]
type DeployOp =
    /// Place a library mod into <c>workshop_wip</c>.
    | Deploy of ModId: uint64 * Mode: DeployMode
    /// Remove a manager-created link or copy from <c>workshop_wip</c>.
    | Undeploy of ModId: uint64
    /// Replace a deployment made with the other mode.
    | Redeploy of ModId: uint64 * Mode: DeployMode
    /// A requested mod that cannot be deployed, with the reason.
    | Blocked of ModId: uint64 * Reason: string

/// The changes needed to make the game folder match a set of enabled mods.
type DeployPlan =
    { /// Changes to carry out, removals first.
      Operations: DeployOp[]
      /// Mods that are already deployed as wanted.
      Unchanged: uint64[] }

/// Works out how to enable and disable mods. This module only plans; it touches no files.
[<RequireQualifiedAccess>]
module Deployment =

    /// Name of the marker file the manager writes into copy-mode deployments so it can
    /// recognise (and safely remove) its own copies.
    [<Literal>]
    let MarkerFileName = ".wrmm-managed"

    /// Computes the operations that turn the current state of <c>workshop_wip</c> into one
    /// where exactly the <paramref name="desired"/> managed mods are deployed.
    ///
    /// Folders the manager did not create are never touched, and a mod that is also an active
    /// Steam subscription is refused, because the game would load it twice.
    [<CompiledName("Plan")>]
    let plan
        (library: seq<uint64>)
        (deployed: seq<DeployedEntry>)
        (desired: seq<uint64>)
        (mode: DeployMode)
        (steamSubscribed: seq<uint64>)
        : DeployPlan =
        let library = HashSet<uint64>(library)
        let subscribed = HashSet<uint64>(steamSubscribed)
        let desired = desired |> Seq.distinct |> Seq.sort |> Seq.toArray
        let wanted = HashSet<uint64>(desired)
        let current = Dictionary<uint64, DeployedKind>()

        for entry in deployed do
            current[entry.ModId] <- entry.Kind

        let wantedKind = if mode = DeployMode.Link then DeployedKind.Link else DeployedKind.Copy
        let removals = ResizeArray<DeployOp>()
        let additions = ResizeArray<DeployOp>()
        let blocked = ResizeArray<DeployOp>()
        let unchanged = ResizeArray<uint64>()

        for KeyValue(id, kind) in current |> Seq.sortBy (fun kv -> kv.Key) do
            if kind <> DeployedKind.Foreign && not (wanted.Contains id) then
                removals.Add(DeployOp.Undeploy id)

        for id in desired do
            match current.TryGetValue id with
            | true, DeployedKind.Foreign ->
                blocked.Add(DeployOp.Blocked(id, "A folder with this id already exists in workshop_wip and was not created by the manager. Adopt it into the library first."))
            | true, kind when kind = wantedKind -> unchanged.Add id
            | true, _ ->
                if library.Contains id then
                    additions.Add(DeployOp.Redeploy(id, mode))
                else
                    blocked.Add(DeployOp.Blocked(id, "The mod is no longer in the library."))
            | _ ->
                if not (library.Contains id) then
                    blocked.Add(DeployOp.Blocked(id, "The mod is not in the library. Download or import it first."))
                elif subscribed.Contains id then
                    blocked.Add(DeployOp.Blocked(id, "The item is an active Steam subscription. Deploying it as well would make the game load it twice."))
                else
                    additions.Add(DeployOp.Deploy(id, mode))

        { Operations = Seq.concat [ removals; additions; blocked ] |> Seq.toArray
          Unchanged = unchanged.ToArray() }

    /// True when the plan changes nothing.
    [<CompiledName("IsNoOp")>]
    let isNoOp (plan: DeployPlan) : bool = plan.Operations.Length = 0

    /// A one-line description of an operation, for dry runs and logs.
    [<CompiledName("Describe")>]
    let describe (op: DeployOp) : string =
        let how mode = if mode = DeployMode.Link then "link" else "copy"

        match op with
        | DeployOp.Deploy(id, mode) -> $"enable {id} ({how mode})"
        | DeployOp.Undeploy id -> $"disable {id}"
        | DeployOp.Redeploy(id, mode) -> $"redeploy {id} ({how mode})"
        | DeployOp.Blocked(id, reason) -> $"skip {id}: {reason}"

    /// The <c>$OWNER_ID</c> a deployed mod should carry under the given policy.
    [<CompiledName("ResolveOwnerId")>]
    let resolveOwnerId (policy: OwnerIdPolicy) (originalOwner: uint64) (localSteamUser: uint64) (custom: uint64) : uint64 =
        match policy with
        | OwnerIdPolicy.LocalSteamUser when localSteamUser <> 0UL -> localSteamUser
        | OwnerIdPolicy.Custom -> custom
        | _ -> originalOwner
