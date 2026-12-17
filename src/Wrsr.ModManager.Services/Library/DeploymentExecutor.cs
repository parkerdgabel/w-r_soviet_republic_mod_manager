using Wrsr.ModManager.Core;

namespace Wrsr.ModManager.Services.Library;

/// <summary>The result of carrying out one deployment operation.</summary>
/// <param name="Operation">The operation that was attempted.</param>
/// <param name="Success">False when it failed or was refused.</param>
/// <param name="Message">What happened, in words.</param>
public sealed record DeployOutcome(DeployOp Operation, bool Success, string Message);

/// <summary>How deployed mods should be written.</summary>
/// <param name="OwnerIdPolicy">What to do with <c>$OWNER_ID</c>.</param>
/// <param name="LocalSteamUser">SteamID64 of the local Steam user, or 0.</param>
/// <param name="CustomOwnerId">Owner id for <see cref="Core.OwnerIdPolicy.Custom"/>.</param>
public sealed record DeployOptions(OwnerIdPolicy OwnerIdPolicy, ulong LocalSteamUser, ulong CustomOwnerId)
{
    /// <summary>Leave every mod's owner id as it is.</summary>
    public static DeployOptions KeepOwner { get; } = new(OwnerIdPolicy.Keep, 0, 0);
}

/// <summary>
/// Carries out a <see cref="DeployPlan"/>: creates and removes the links or copies in the game's
/// <c>workshop_wip</c> folder. It only ever removes entries the manager created itself.
/// </summary>
public sealed class DeploymentExecutor
{
    private readonly GameInstall _game;
    private readonly ManagedLibrary _library;

    /// <summary>Creates an executor for one game copy and library.</summary>
    public DeploymentExecutor(GameInstall game, ManagedLibrary library)
    {
        _game = game;
        _library = library;
    }

    /// <summary>
    /// Executes every operation of the plan in order. A failure is reported in the outcome and
    /// does not stop the remaining operations. With <paramref name="dryRun"/> nothing is changed.
    /// </summary>
    public IReadOnlyList<DeployOutcome> Apply(DeployPlan plan, DeployOptions options, bool dryRun = false)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var outcomes = new List<DeployOutcome>();

        foreach (var operation in plan.Operations)
        {
            if (operation is DeployOp.Blocked blocked)
            {
                outcomes.Add(new DeployOutcome(operation, false, blocked.Reason));
                continue;
            }

            if (dryRun)
            {
                outcomes.Add(new DeployOutcome(operation, true, "Would " + Deployment.Describe(operation) + "."));
                continue;
            }

            try
            {
                outcomes.Add(new DeployOutcome(operation, true, Execute(operation, options)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                outcomes.Add(new DeployOutcome(operation, false, ex.Message));
            }
        }

        return outcomes;
    }

    private string Execute(DeployOp operation, DeployOptions options)
    {
        switch (operation)
        {
            case DeployOp.Undeploy undeploy:
                Remove(undeploy.ModId);
                return "Disabled.";

            case DeployOp.Redeploy redeploy:
                Remove(redeploy.ModId);
                return Place(redeploy.ModId, redeploy.Mode, options);

            case DeployOp.Deploy deploy:
                return Place(deploy.ModId, deploy.Mode, options);

            default:
                throw new InvalidOperationException("Unknown deployment operation.");
        }
    }

    private string Place(ulong id, DeployMode mode, DeployOptions options)
    {
        var source = _library.ModPath(id);
        if (!Directory.Exists(source))
        {
            throw new InvalidOperationException($"Mod {id} is not in the library.");
        }

        var target = Path.Combine(_game.WorkshopWipPath, id.ToString());
        if (Directory.Exists(target) || DirectoryLink.IsLink(target))
        {
            throw new InvalidOperationException($"'{target}' already exists.");
        }

        var ownerNote = ApplyOwnerPolicy(id, options);
        Directory.CreateDirectory(_game.WorkshopWipPath);

        if (mode == DeployMode.Link)
        {
            try
            {
                DirectoryLink.Create(target, source);
                return "Enabled (linked)." + ownerNote;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // Some file systems (FAT/exFAT, some network shares) cannot hold links; a copy always works.
                CopyWithMarker(source, target);
                return $"Enabled (copied, because a link could not be created: {ex.Message})." + ownerNote;
            }
        }

        CopyWithMarker(source, target);
        return "Enabled (copied)." + ownerNote;
    }

    private static void CopyWithMarker(string source, string target)
    {
        FileOps.CopyDirectory(source, target);
        File.WriteAllText(
            Path.Combine(target, Deployment.MarkerFileName),
            "This folder is a copy made by WRSR Mod Manager. It is replaced or removed when the mod is updated or disabled.\n");
    }

    private void Remove(ulong id)
    {
        var target = Path.Combine(_game.WorkshopWipPath, id.ToString());

        if (DirectoryLink.IsLink(target))
        {
            var linkTarget = DirectoryLink.GetTarget(target);
            if (linkTarget is null || !FileOps.IsInside(_library.RootPath, linkTarget))
            {
                throw new InvalidOperationException($"'{target}' is a link the manager did not create; it was left alone.");
            }

            DirectoryLink.Remove(target);
            return;
        }

        if (!Directory.Exists(target))
        {
            return;
        }

        if (!File.Exists(Path.Combine(target, Deployment.MarkerFileName)))
        {
            throw new InvalidOperationException($"'{target}' was not created by the manager; it was left alone.");
        }

        FileOps.DeleteDirectory(target);
    }

    /// <summary>Rewrites <c>$OWNER_ID</c> in the library copy when the policy asks for a different value.</summary>
    private string ApplyOwnerPolicy(ulong id, DeployOptions options)
    {
        var configPath = Path.Combine(_library.ModPath(id), GameIds.WorkshopConfigFileName);
        if (!File.Exists(configPath))
        {
            return "";
        }

        var decoded = WorkshopConfigModule.Decode(File.ReadAllBytes(configPath));
        var current = WorkshopConfigModule.Parse(decoded.Text).OwnerId;
        var metadata = _library.ReadMetadata(id);
        var original = metadata.OriginalOwnerId != 0 ? metadata.OriginalOwnerId : current;
        var wanted = Deployment.ResolveOwnerId(options.OwnerIdPolicy, original, options.LocalSteamUser, options.CustomOwnerId);

        if (wanted == current)
        {
            return "";
        }

        if (metadata.OriginalOwnerId == 0)
        {
            metadata.OriginalOwnerId = current;
            _library.WriteMetadata(metadata);
        }

        var updated = WorkshopConfigModule.SetOwnerId(decoded.Text, wanted);
        Settings.AtomicFile.WriteAllBytes(configPath, WorkshopConfigModule.Encode(updated, decoded.Encoding));
        return $" Owner id set to {wanted}.";
    }
}
