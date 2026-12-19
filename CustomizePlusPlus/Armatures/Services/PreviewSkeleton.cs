using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Interop;

namespace CustomizePlusPlus.Armatures.Services;

/// <summary> When <see cref="PreviewSkeleton"/> builds, rebuilds or drops the own character's armature. </summary>
internal static class PreviewSkeletonRules
{
    /// <summary> How long an armature outlives its character, so a loading screen or a cutscene doesn't rebuild it. </summary>
    public static readonly TimeSpan KeepUnseen = TimeSpan.FromSeconds(30);

    /// <summary> How recently the character was seen for the armature to count as visible. </summary>
    public static readonly TimeSpan VisibleFor = TimeSpan.FromSeconds(1);

    public enum Step
    {
        None,
        Create,
        Rebuild,
        Drop,
    }

    /// <summary> Whether <see cref="Decide"/> looks at the skeleton: only for a built armature of the rendered character. </summary>
    public static bool NeedsSkeletonCheck(bool hasArmature, bool playerRendered, bool samePlayer, bool isBuilt)
        => hasArmature && playerRendered && samePlayer && isBuilt;

    /// <param name="skeletonChanged"> Read only when <see cref="NeedsSkeletonCheck"/> is true. </param>
    public static Step Decide(bool hasArmature, bool playerRendered, bool samePlayer, bool isBuilt, bool skeletonChanged, TimeSpan unseenFor)
    {
        if (!playerRendered)
            return hasArmature && unseenFor > KeepUnseen ? Step.Drop : Step.None;
        if (!hasArmature || !samePlayer)
            return Step.Create;

        return !isBuilt || skeletonChanged ? Step.Rebuild : Step.None;
    }
}

/// <summary>
/// The own character's skeleton, read-only, for the editor's overlay, map and bone list: bone names and indices, parents, twins,
/// reference poses. Kept up to date once a frame with the checks the old armature engine made (built from the first object of
/// the character, rebuilt when its skeleton changes). It binds no template and applies nothing: Customize+ does.
/// </summary>
public sealed unsafe class PreviewSkeleton : IDisposable
{
    private readonly ActorObjectManager _objectManager;
    private readonly GameObjectService _gameObjectService;
    private readonly IFramework _framework;
    private readonly Logger _logger;
    private bool _failed;

    /// <summary> The own character's armature, null until a rendered character was found. </summary>
    public Armature? Armature { get; private set; }

    public PreviewSkeleton(ActorObjectManager objectManager, GameObjectService gameObjectService, IFramework framework, Logger logger)
    {
        _objectManager = objectManager;
        _gameObjectService = gameObjectService;
        _framework = framework;
        _logger = logger;

        _framework.Update += OnUpdate;
    }

    public void Dispose()
        => _framework.Update -= OnUpdate;

    /// <summary>
    /// Captures the poses of the character's objects (its GPose copy too) into <paramref name="snapshot"/>, which keeps only its
    /// watched target. Call from the render hook, on the framework thread.
    /// </summary>
    internal void CapturePoses(RenderedPoseSnapshot snapshot)
    {
        if (!snapshot.HasTarget || Armature == null || !_objectManager.TryGetValue(Armature.ActorIdentifier, out var data))
            return;

        foreach (var actor in data.Objects)
            if (actor.Valid)
                snapshot.CaptureIfTarget(actor.Model.AsCharacterBase);
    }

    /// <summary> The draw object the character is shown with (in GPose its copy, which comes last), null when none is rendered. </summary>
    internal CharacterBase* ShownModel()
    {
        if (Armature == null || !_objectManager.TryGetValue(Armature.ActorIdentifier, out var data))
            return null;

        for (var i = data.Objects.Count - 1; i >= 0; --i)
        {
            var actor = data.Objects[i];
            if (actor.Valid && actor.IsRenderedByGame() && actor.Model.AsCharacterBase != null)
                return actor.Model.AsCharacterBase;
        }

        return null;
    }

    private void OnUpdate(IFramework _)
    {
        if (_failed)
            return;

        try
        {
            Refresh(DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            //once: a broken read would throw every frame
            _failed = true;
            Armature = null;
            _logger.Error($"Reading the own character's skeleton failed, the editor's overlay stays off until a reload:\n{ex}");
        }
    }

    private void Refresh(DateTime now)
    {
        var player = _gameObjectService.GetCurrentPlayerActorIdentifier();
        var identifier = player.IsValid ? player.CreatePermanent() : ActorIdentifier.Invalid;

        //in cutscenes the game makes a copy of the character and object #0, so one of its objects must be rendered
        Actor actor = default;
        var rendered = false;
        if (identifier.IsValid && _objectManager.TryGetValue(identifier, out var data) && data.Objects is { Count: > 0 } objects
         && objects.Any(x => x.IsRenderedByGame()))
        {
            rendered = true;
            actor = objects[0]; //all other objects are a copy of the first
        }

        var armature = Armature;
        var has = armature != null;
        var same = has && armature!.ActorIdentifier == identifier;
        var built = has && armature!.IsBuilt;
        var changed = PreviewSkeletonRules.NeedsSkeletonCheck(has, rendered, same, built) && armature!.IsSkeletonUpdated(actor.Model.AsCharacterBase);

        switch (PreviewSkeletonRules.Decide(has, rendered, same, built, changed, has ? now - armature!.LastSeen : TimeSpan.Zero))
        {
            case PreviewSkeletonRules.Step.Create:
                armature = Armature = new Armature(identifier);
                armature.RebuildSkeleton(actor.Model.AsCharacterBase);
                break;
            case PreviewSkeletonRules.Step.Rebuild:
                _logger.Debug($"Skeleton of {armature} has changed");
                armature!.RebuildSkeleton(actor.Model.AsCharacterBase);
                break;
            case PreviewSkeletonRules.Step.Drop:
                _logger.Debug($"Dropping {armature}: its character is gone");
                Armature = null;
                return;
        }

        if (armature == null)
            return;

        if (rendered)
            armature.UpdateLastSeen(now);
        armature.IsVisible = armature.LastSeen + PreviewSkeletonRules.VisibleFor >= now;
    }
}
