module Wrsr.ModManager.Core.Tests.DeploymentTests

open FsCheck.Xunit
open Xunit
open Wrsr.ModManager.Core
open Wrsr.ModManager.Core.Tests.Samples

let private entry id kind : DeployedEntry = { ModId = id; Kind = kind }

[<Fact>]
let ``enables what is wanted and disables what is not`` () =
    let plan =
        Deployment.plan [ 1UL; 2UL; 3UL ] [ entry 1UL DeployedKind.Link; entry 2UL DeployedKind.Link ] [ 3UL; 1UL ] DeployMode.Link []

    Assert.Equal<DeployOp[]>([| DeployOp.Undeploy 2UL; DeployOp.Deploy(3UL, DeployMode.Link) |], plan.Operations)
    Assert.Equal<uint64[]>([| 1UL |], plan.Unchanged)
    Assert.False(Deployment.isNoOp plan)

[<Fact>]
let ``nothing to do is a no-op`` () =
    Assert.True(Deployment.isNoOp (Deployment.plan [ 1UL ] [ entry 1UL DeployedKind.Copy ] [ 1UL ] DeployMode.Copy []))
    Assert.True(Deployment.isNoOp (Deployment.plan [] [] [] DeployMode.Link []))

[<Fact>]
let ``folders the manager did not create are never touched`` () =
    let plan = Deployment.plan [ 1UL ] [ entry 9UL DeployedKind.Foreign; entry 1UL DeployedKind.Foreign ] [ 1UL ] DeployMode.Link []
    let op = Assert.Single plan.Operations

    match op with
    | DeployOp.Blocked(1UL, reason) -> Assert.Contains("Adopt", reason)
    | other -> failwith $"unexpected {other}"

[<Fact>]
let ``refuses mods that are missing or already loaded by Steam`` () =
    let plan = Deployment.plan [ 1UL ] [] [ 1UL; 2UL ] DeployMode.Link [ 1UL ]

    Assert.All(
        plan.Operations,
        (fun op ->
            match op with
            | DeployOp.Blocked _ -> ()
            | other -> failwith $"unexpected {other}")
    )

    Assert.Equal(2, plan.Operations.Length)

[<Fact>]
let ``switching mode redeploys`` () =
    let plan = Deployment.plan [ 1UL ] [ entry 1UL DeployedKind.Copy ] [ 1UL ] DeployMode.Link []
    Assert.Equal<DeployOp[]>([| DeployOp.Redeploy(1UL, DeployMode.Link) |], plan.Operations)

[<Fact>]
let ``descriptions are readable`` () =
    Assert.Equal("enable 5 (link)", Deployment.describe (DeployOp.Deploy(5UL, DeployMode.Link)))
    Assert.Equal("disable 5", Deployment.describe (DeployOp.Undeploy 5UL))
    Assert.StartsWith("skip 5:", Deployment.describe (DeployOp.Blocked(5UL, "why")))

[<Property>]
let ``carrying out a plan leaves exactly the deployable wanted mods`` (library: Set<byte>, deployed: Set<byte>, desired: Set<byte>, copy: bool) =
    let ids (s: Set<byte>) = s |> Seq.map uint64 |> List.ofSeq
    let mode = if copy then DeployMode.Copy else DeployMode.Link
    let kind = if copy then DeployedKind.Copy else DeployedKind.Link
    // Everything currently deployed came from the library.
    let before = Set.intersect deployed library
    let plan = Deployment.plan (ids library) (ids before |> List.map (fun id -> entry id kind)) (ids desired) mode []

    let after =
        plan.Operations
        |> Array.fold
            (fun (state: Set<uint64>) op ->
                match op with
                | DeployOp.Deploy(id, _)
                | DeployOp.Redeploy(id, _) -> state.Add id
                | DeployOp.Undeploy id -> state.Remove id
                | DeployOp.Blocked _ -> state)
            (before |> Set.map uint64)

    after = (Set.intersect desired library |> Set.map uint64)

[<Property>]
let ``planning twice changes nothing the second time`` (library: Set<byte>, desired: Set<byte>) =
    let ids (s: Set<byte>) = s |> Seq.map uint64 |> List.ofSeq
    let wanted = Set.intersect desired library
    let deployed = ids wanted |> List.map (fun id -> entry id DeployedKind.Link)
    Deployment.isNoOp (Deployment.plan (ids library) deployed (ids wanted) DeployMode.Link [])

[<Theory>]
[<InlineData(OwnerIdPolicy.Keep, 10UL)>]
[<InlineData(OwnerIdPolicy.LocalSteamUser, 20UL)>]
[<InlineData(OwnerIdPolicy.Custom, 30UL)>]
let ``owner id policy`` (policy: OwnerIdPolicy, expected: uint64) =
    Assert.Equal(expected, Deployment.resolveOwnerId policy 10UL 20UL 30UL)

[<Fact>]
let ``owner id falls back to the original when no Steam user is known`` () =
    Assert.Equal(10UL, Deployment.resolveOwnerId OwnerIdPolicy.LocalSteamUser 10UL 0UL 30UL)

[<Fact>]
let ``profiles toggle mods and stay sorted`` () =
    let p = Profile.create "Trains" null now
    Assert.Equal("", p.Description)
    let p2 = Profile.setEnabled (Profile.setEnabled (Profile.setEnabled p 5UL true now) 2UL true now) 5UL true now
    Assert.Equal<uint64[]>([| 2UL; 5UL |], p2.EnabledMods)
    Assert.Equal<uint64[]>([| 2UL |], (Profile.setEnabled p2 5UL false now).EnabledMods)
    Assert.Equal<uint64[]>([| 1UL; 3UL |], (Profile.withMods p2 [ 3UL; 1UL; 3UL ] now).EnabledMods)
