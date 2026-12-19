using CustomizePlusPlus.Core.Data;
using Penumbra.GameData.Actors;

namespace CustomizePlusPlus.Bridge;

/// <summary> Between our own value types and the Cplus*Data copies. </summary>
internal static class CplusConvert
{
    public static CplusBoneData ToData(BoneTransform bone)
        => new(bone.Translation, bone.Rotation, bone.Scaling, bone.ChildScaling,
            bone.PropagateTranslation, bone.PropagateRotation, bone.PropagateScale, bone.ChildScalingIndependent);

    public static BoneTransform ToBone(CplusBoneData bone)
        => new()
        {
            Translation             = bone.Translation,
            Rotation                = bone.Rotation,
            Scaling                 = bone.Scaling,
            ChildScaling            = bone.ChildScaling,
            PropagateTranslation    = bone.PropagateTranslation,
            PropagateRotation       = bone.PropagateRotation,
            PropagateScale          = bone.PropagateScale,
            ChildScalingIndependent = bone.ChildScalingIndependent,
        };

    /// <summary> Whether the two hold the same values; compared after conversion, so our setters' snapping can't make a difference. </summary>
    public static bool SameBone(BoneTransform a, BoneTransform b)
        => a.Translation == b.Translation
            && a.Rotation == b.Rotation
            && a.Scaling == b.Scaling
            && a.ChildScaling == b.ChildScaling
            && a.PropagateTranslation == b.PropagateTranslation
            && a.PropagateRotation == b.PropagateRotation
            && a.PropagateScale == b.PropagateScale
            && a.ChildScalingIndependent == b.ChildScalingIndependent;

    /// <summary> The fields Customize+'s <c>ActorManager.CreateIndividual</c> takes; the shared 16-bit field is read as <see cref="ActorIdentifier.Index"/>. </summary>
    public static CplusActorData ToData(ActorIdentifier actor)
        => new((int)actor.Type, actor.PlayerName.IsEmpty ? string.Empty : actor.PlayerName.ToString(), actor.Index.Index, (int)actor.Kind,
            actor.DataId.Id);
}
