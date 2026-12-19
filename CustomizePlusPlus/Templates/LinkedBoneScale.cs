using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// Bones whose scale edits also scale another bone, one direction only. IVCS bodies weight the breast mesh to iv_c_mune, a child of
/// j_mune, and a scale without propagation applies only to the bone itself, so scaling j_mune alone would show nothing on them.
/// </summary>
internal static class LinkedBoneScale
{
    /// <summary> The bone that follows <paramref name="bone"/>'s scale, or null if none does. </summary>
    public static string? FollowerOf(string bone)
        => bone switch
        {
            "j_mune_l" => "iv_c_mune_l",
            "j_mune_r" => "iv_c_mune_r",
            _ => null,
        };

    /// <summary> Whether the scale or its propagation differs; a null transform counts as the default one. </summary>
    public static bool ScaleStateChanged(BoneTransform? before, BoneTransform? after)
    {
        before ??= new BoneTransform();
        after ??= new BoneTransform();
        return before.Scaling != after.Scaling || before.PropagateScale != after.PropagateScale;
    }

    /// <summary>
    /// A new transform for the follower: its own values with the leader's scale, or no scale when the leader propagates its scale
    /// (the follower is its descendant and already gets it). Null transforms count as the default one.
    /// </summary>
    public static BoneTransform FollowerTransform(BoneTransform? leader, BoneTransform? follower)
    {
        leader ??= new BoneTransform();
        var result = follower?.DeepCopy() ?? new BoneTransform();
        result.Scaling = leader.PropagateScale ? Vector3.One : leader.Scaling;
        return result;
    }
}
