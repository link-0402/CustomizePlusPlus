using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// An edit of the primary bone made to every selected bone, as Instant Pose's <c>PoseChange.FromFields</c> does it: each bone takes the
/// change the primary took since the edit began, worked out from its own values then. Positions take the same delta, scales the same
/// ratio, rotations the same delta per euler angle from the value fields and the same turn in the bone's own frame from the gizmo.
/// Which bones a mirror or a scale link may write is planned here too, so no bone is written twice. Pure, so the offline tests cover it.
/// </summary>
internal static class MultiBoneEdit
{
    /// <summary> A primary's scale this close to 0 on an axis can't be divided by; the bones then take its change there as a delta. </summary>
    public const float ZeroScale = 1e-6f;

    /// <summary> How the primary's change is taken over by the other bones. </summary>
    public enum Kind
    {
        /// <summary> Per axis: a delta, or for a scale the ratio. A rotation's delta is per euler angle, as a value field changes one. </summary>
        PerAxis,

        /// <summary> The "All" scale field: one ratio, from the value the field showed when the edit began, on every axis. </summary>
        Uniform,

        /// <summary> A rotation from the gizmo: the primary's turn in its own frame, made in each bone's own frame. </summary>
        Turn,
    }

    /// <summary>
    /// One edited bone and what its edit may also write, as <see cref="TemplateEditorManager.ModifyBoneTransformMirrored"/> takes it:
    /// <paramref name="Twin"/> gets the mirror of the edit (null for none), <paramref name="LinkBone"/> and <paramref name="LinkTwin"/>
    /// say whether the bone's and the twin's scale followers (<see cref="LinkedBoneScale"/>) follow.
    /// </summary>
    public readonly record struct Target(string Bone, string? Twin, bool LinkBone, bool LinkTwin);

    /// <summary> <paramref name="bones"/> without repeats, <paramref name="primary"/> first. </summary>
    public static List<string> PrimaryFirst(IEnumerable<string> bones, string primary)
    {
        var result = new List<string> { primary };
        var seen = new HashSet<string>(StringComparer.Ordinal) { primary };
        foreach (var bone in bones)
        {
            if (seen.Add(bone))
                result.Add(bone);
        }

        return result;
    }

    /// <summary>
    /// The edits for the selected <paramref name="bones"/>, primary first. A selected bone takes its own change, unless it is the twin of
    /// a bone before it: while mirroring a pair stays symmetric, the first of the two takes the change and mirrors it to the other, as an
    /// edit of one bone does. An unselected twin is mirrored to, and a scale follower follows only when neither selected nor mirrored to,
    /// so each bone is written once. A follower is linked whatever the edit: a mirror writes the twin's whole transform, its scale too,
    /// and the manager only carries a scale over when it changed.
    /// </summary>
    /// <param name="twinOf"> The twin an edit of a bone mirrors to, null when not mirroring. </param>
    /// <param name="followerOf"> The bone that follows a bone's scale; <see cref="LinkedBoneScale.FollowerOf"/> when null. </param>
    public static List<Target> Plan(IReadOnlyList<string> bones, Func<string, string?> twinOf, Func<string, string?>? followerOf = null)
    {
        followerOf ??= LinkedBoneScale.FollowerOf;
        var selected = new HashSet<string>(bones, StringComparer.Ordinal);
        var written = new HashSet<string>(selected, StringComparer.Ordinal);
        var covered = new HashSet<string>(StringComparer.Ordinal);

        //mirrors first, then followers: a bone both would reach is mirrored to
        var pairs = new List<(string Bone, string? Twin)>(selected.Count);
        foreach (var bone in bones)
        {
            if (!covered.Add(bone))
                continue;

            var twin = twinOf(bone);
            if (twin != null && !covered.Contains(twin) && (selected.Contains(twin) || written.Add(twin)))
                covered.Add(twin);
            else
                twin = null;
            pairs.Add((bone, twin));
        }

        var targets = new List<Target>(pairs.Count);
        foreach (var (bone, twin) in pairs)
            targets.Add(new Target(bone, twin, Follows(bone), twin != null && Follows(twin)));

        return targets;

        bool Follows(string leader)
            => followerOf(leader) is { } follower && written.Add(follower);
    }

    /// <summary> Every bone <paramref name="plan"/> may write, in the order it writes them. </summary>
    public static List<string> Writes(IEnumerable<Target> plan, Func<string, string?>? followerOf = null)
    {
        followerOf ??= LinkedBoneScale.FollowerOf;
        var result = new List<string>();
        foreach (var target in plan)
        {
            result.Add(target.Bone);
            if (target.Twin != null)
                result.Add(target.Twin);
            if (target.LinkBone && followerOf(target.Bone) is { } follower)
                result.Add(follower);
            if (target.LinkTwin && target.Twin != null && followerOf(target.Twin) is { } twinFollower)
                result.Add(twinFollower);
        }

        return result;
    }

    /// <summary>
    /// <paramref name="names"/> without repeats, the scale followers of others among them last: resetting or reverting a leader carries
    /// its scale over to its follower, and the follower's own reset or revert comes after.
    /// </summary>
    public static List<string> ResetOrder(IEnumerable<string> names, Func<string, string?>? followerOf = null)
    {
        followerOf ??= LinkedBoneScale.FollowerOf;
        var distinct = names.Distinct(StringComparer.Ordinal).ToList();
        var followers = distinct.Select(followerOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return [.. distinct.Where(name => !followers.Contains(name)), .. distinct.Where(followers.Contains)];
    }

    /// <summary>
    /// <paramref name="boneStart"/> with the change the primary took in <paramref name="attribute"/> since <paramref name="primaryStart"/>:
    /// it was handed <paramref name="value"/> and now reads <paramref name="primaryNow"/> (its propagation, its child scaling's link). A part
    /// the primary kept stays as the bone had it. Child scaling only goes to bones that propagate their scale, the only ones that have it.
    /// </summary>
    public static BoneTransform Apply(BoneAttribute attribute, BoneTransform primaryStart, BoneTransform primaryNow, Vector3 value,
        BoneTransform boneStart, Kind kind = Kind.PerAxis)
    {
        var result = new BoneTransform(boneStart);
        var startValue = ValueOf(primaryStart, attribute);

        if (attribute == BoneAttribute.ChildScaling)
        {
            if (!boneStart.PropagateScale)
                return result;

            //the link toggled: unlinked, a bone's child scaling starts from its own scale, as the primary's does
            if (primaryNow.ChildScalingIndependent != primaryStart.ChildScalingIndependent)
            {
                result.ChildScalingIndependent = primaryNow.ChildScalingIndependent;
                result.ChildScaling = primaryNow.ChildScalingIndependent ? boneStart.Scaling : Vector3.One;
                return result;
            }

            if (value != startValue)
                result.ChildScaling = Changed(attribute, startValue, value, boneStart.ChildScaling, kind);
            return result;
        }

        var startPropagate = PropagatesOf(primaryStart, attribute);
        var propagate = PropagatesOf(primaryNow, attribute);
        if (value == startValue && propagate == startPropagate)
            return result;

        result.UpdateAttribute(attribute, Changed(attribute, startValue, value, ValueOf(boneStart, attribute), kind),
            propagate == startPropagate ? PropagatesOf(boneStart, attribute) : propagate);
        return result;
    }

    /// <summary>
    /// <paramref name="boneStart"/> with the change from <paramref name="primaryStart"/> to <paramref name="primaryNow"/>:
    /// <list type="bullet">
    /// <item><see cref="Kind.PerAxis"/>: per axis a delta, a rotation's taken the short way round, or for a scale the ratio, a delta where the
    /// primary started at 0; an axis the primary kept stays as it was.</item>
    /// <item><see cref="Kind.Uniform"/>: a scale's one ratio from the value the "All" field showed (<see cref="AllFieldValue"/>) to
    /// <paramref name="primaryNow"/>'s, on every axis, a delta when the field showed 0.</item>
    /// <item><see cref="Kind.Turn"/>: a rotation's turn, the primary's in its own frame made in the bone's own frame.</item>
    /// </list>
    /// </summary>
    public static Vector3 Changed(BoneAttribute attribute, Vector3 primaryStart, Vector3 primaryNow, Vector3 boneStart, Kind kind = Kind.PerAxis)
    {
        if (primaryNow == primaryStart)
            return boneStart;

        switch (kind)
        {
            case Kind.Turn when attribute == BoneAttribute.Rotation:
                return Turned(primaryStart, primaryNow, boneStart);
            case Kind.Uniform:
                var shown = AllFieldValue(primaryStart);
                var now = primaryNow.X;
                if (now == shown)
                    return boneStart;
                return MathF.Abs(shown) < ZeroScale ? boneStart + new Vector3(now - shown) : boneStart * (now / shown);
            default:
                return new Vector3(Changed(attribute, primaryStart.X, primaryNow.X, boneStart.X),
                    Changed(attribute, primaryStart.Y, primaryNow.Y, boneStart.Y),
                    Changed(attribute, primaryStart.Z, primaryNow.Z, boneStart.Z));
        }
    }

    /// <summary> The value a scale's "All" field shows: the scale when it is the same on every axis, else 1. </summary>
    public static float AllFieldValue(Vector3 scale)
        => scale.X == scale.Y && scale.Y == scale.Z ? scale.X : 1.0f;

    /// <summary>
    /// <paramref name="boneStart"/> (euler degrees) turned in its own frame as the primary turned in its own from
    /// <paramref name="primaryStart"/> to <paramref name="primaryNow"/>. Taken through quaternions: the euler angles of a turn can jump
    /// to another branch (pitch past 90), where a per-angle delta would throw the other bones around.
    /// </summary>
    public static Vector3 Turned(Vector3 primaryStart, Vector3 primaryNow, Vector3 boneStart)
    {
        var turn = Quaternion.Multiply(Quaternion.Inverse(GizmoMath.FromEulerDegrees(primaryStart)), GizmoMath.FromEulerDegrees(primaryNow));
        return GizmoMath.ToEulerDegrees(Quaternion.Normalize(Quaternion.Multiply(GizmoMath.FromEulerDegrees(boneStart), turn)));
    }

    public static Vector3 ValueOf(BoneTransform transform, BoneAttribute attribute)
        => attribute switch
        {
            BoneAttribute.Position => transform.Translation,
            BoneAttribute.Rotation => transform.Rotation,
            BoneAttribute.ChildScaling => transform.ChildScaling,
            _ => transform.Scaling,
        };

    public static bool PropagatesOf(BoneTransform transform, BoneAttribute attribute)
        => attribute switch
        {
            BoneAttribute.Position => transform.PropagateTranslation,
            BoneAttribute.Rotation => transform.PropagateRotation,
            _ => transform.PropagateScale,
        };

    private static float Changed(BoneAttribute attribute, float start, float now, float bone)
    {
        if (now == start)
            return bone;

        return attribute switch
        {
            BoneAttribute.Scale or BoneAttribute.ChildScaling => MathF.Abs(start) < ZeroScale ? bone + (now - start) : bone * (now / start),
            BoneAttribute.Rotation => bone + WrapDegrees(now - start),
            _ => bone + (now - start),
        };
    }

    /// <summary> <paramref name="degrees"/> as a turn between -180 and 180. </summary>
    private static float WrapDegrees(float degrees)
    {
        degrees %= 360;
        if (degrees > 180)
            degrees -= 360;
        else if (degrees < -180)
            degrees += 360;

        return degrees;
    }
}
