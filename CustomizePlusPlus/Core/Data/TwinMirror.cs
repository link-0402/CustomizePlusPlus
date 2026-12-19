using CustomizePlusPlus.UI.Windows.BoneGizmo;

namespace CustomizePlusPlus.Core.Data;

/// <summary>
/// How Mirror Mode turns an edit of a bone into the edit of its left/right twin, worked out from the two bones' reference poses.
/// Only uses System.Numerics so it can be tested without the game.
/// </summary>
/// <remarks>
/// The mirror is the character's sagittal plane, M = diag(-1, 1, 1) in model space. An edit's rotation and translation are in the
/// bone's own frame, so the twin's edit is the bone's edit seen through S = twin^T · M · bone (both frames as column matrices):
/// translation t' = S·t, and a turn by θ about axis n becomes a turn by det(S)·θ about S·n. Most pairs come out as a Z flip
/// (<see cref="BoneTransform.GetStandardReflection"/>), a few as an X or Y flip, and some IVCS bones as no axis flip at all.
/// S is kept in System.Numerics' row-vector layout: row i is where the bone's axis i lands in the twin's frame, so
/// <see cref="Vector3.TransformNormal(Vector3, Matrix4x4)"/> applies it.
/// </remarks>
internal static class TwinMirror
{
    /// <summary> Farthest the twin may sit from the bone's mirror image, in model units (metres). </summary>
    public const float MaxMirrorDistance = 0.005f;

    /// <summary> How close to a diagonal of +-1 the mirror must be to be treated as a plain axis flip. </summary>
    private const float AxisFlipTolerance = 1e-3f;

    /// <summary>
    /// The mirror from a bone's frame to its twin's, from their model space reference transforms.
    /// Null when the twin does not sit at the bone's mirror image (within <see cref="MaxMirrorDistance"/>), or a transform is
    /// unusable (a zero scaled reference bone has no rotation).
    /// </summary>
    public static Matrix4x4? Between(Vector3 bonePosition, Quaternion boneRotation, Vector3 twinPosition, Quaternion twinRotation)
    {
        //written so a NaN distance fails too
        if (!(Vector3.Distance(Mirror(bonePosition), twinPosition) <= MaxMirrorDistance))
            return null;

        boneRotation = Quaternion.Normalize(boneRotation);
        var toTwin = Quaternion.Inverse(Quaternion.Normalize(twinRotation));
        var x = Image(Vector3.UnitX);
        var y = Image(Vector3.UnitY);
        var z = Image(Vector3.UnitZ);
        if (!IsFinite(x) || !IsFinite(y) || !IsFinite(z))
            return null;

        return new Matrix4x4(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1);

        //the bone's axis in model space, mirrored, then read in the twin's frame
        Vector3 Image(Vector3 axis)
            => Vector3.Transform(Mirror(Vector3.Transform(axis, boneRotation)), toTwin);
    }

    /// <summary>
    /// The twin's edit for <paramref name="transform"/> under <paramref name="mirror"/> (from <see cref="Between"/>). Scale, child
    /// scaling and the propagation flags are copied as they are, as the fixed reflections do; for a mirror that is not an axis flip
    /// that is only an approximation of the scale.
    /// </summary>
    public static BoneTransform Reflect(BoneTransform transform, in Matrix4x4 mirror)
    {
        var result = new BoneTransform(transform);

        if (IsAxisFlip(mirror, out var signs))
        {
            //each euler component turns about one local axis (X about Y, Y about X, Z about Z) and keeps its place in the order
            var det = signs.X * signs.Y * signs.Z;
            var rotation = transform.Rotation;
            result.Translation = WithoutNegativeZero(transform.Translation * signs);
            result.Rotation = WithoutNegativeZero(new Vector3(det * signs.Y * rotation.X, det * signs.X * rotation.Y, det * signs.Z * rotation.Z));
            return result;
        }

        result.Translation = Vector3.TransformNormal(transform.Translation, mirror);

        var q = GizmoMath.FromEulerDegrees(transform.Rotation);
        var axis = Vector3.TransformNormal(new Vector3(q.X, q.Y, q.Z), mirror) * MathF.Sign(mirror.GetDeterminant());
        result.Rotation = GizmoMath.ToEulerDegrees(new Quaternion(axis, q.W));
        return result;
    }

    private static Vector3 Mirror(Vector3 v)
        => new(-v.X, v.Y, v.Z);

    private static bool IsFinite(Vector3 v)
        => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary> True when <paramref name="mirror"/> only flips axes, with the sign of each axis in <paramref name="signs"/>. </summary>
    private static bool IsAxisFlip(in Matrix4x4 mirror, out Vector3 signs)
    {
        signs = new Vector3(MathF.Sign(mirror.M11), MathF.Sign(mirror.M22), MathF.Sign(mirror.M33));
        return MathF.Abs(mirror.M12) < AxisFlipTolerance && MathF.Abs(mirror.M13) < AxisFlipTolerance
            && MathF.Abs(mirror.M21) < AxisFlipTolerance && MathF.Abs(mirror.M23) < AxisFlipTolerance
            && MathF.Abs(mirror.M31) < AxisFlipTolerance && MathF.Abs(mirror.M32) < AxisFlipTolerance
            && MathF.Abs(MathF.Abs(mirror.M11) - 1) < AxisFlipTolerance
            && MathF.Abs(MathF.Abs(mirror.M22) - 1) < AxisFlipTolerance
            && MathF.Abs(MathF.Abs(mirror.M33) - 1) < AxisFlipTolerance;
    }

    //-0 + 0 is +0, so a flipped zero shows as 0 in the editor
    private static Vector3 WithoutNegativeZero(Vector3 v)
        => v + Vector3.Zero;
}
