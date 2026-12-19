using System.Numerics;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary> What the point gizmo does to the picked point. </summary>
internal enum PointEditMode
{
    Move,
    Rotate,
    Scale,
}

/// <summary> How much each bone follows a picked point: factors per bone id, largest first, and how much the point itself follows. </summary>
/// <param name="LeftOut"> Bone ids weighted at the point that were excluded. </param>
internal sealed record PointFit((int Bone, float Factor)[] Factors, float Follow, int[] LeftOut);

/// <summary> One bone's edit values; propagation flags and child scaling stay as they were. </summary>
internal readonly record struct PointBoneEdit(Vector3 Translation, Vector3 Rotation, Vector3 Scaling);

/// <summary> The point gizmo's movement since drag start, worked out once per frame for every bone. </summary>
/// <param name="Delta"> Model space movement of the gizmo. </param>
/// <param name="Axis"> Model space axis the gizmo turns about. </param>
/// <param name="Angle"> Signed turn about <paramref name="Axis"/> in radians, unwrapped over the drag, so it may pass 180° and 360°. </param>
/// <param name="Ratio"> Scale per model axis, 1 for an axis that has not really scaled. </param>
/// <param name="Moved"> False when the gizmo has not really moved for the mode, which leaves every edit as it was. </param>
internal readonly record struct PointGizmoChange(Vector3 Delta, Vector3 Axis, float Angle, Vector3 Ratio, bool Moved);

/// <summary>
/// A rotate drag's turn so far: the axis taken from its first frame that turned, and the last unwrapped angle. ImGuizmo's rings turn
/// about one fixed axis per drag, so following the angle from frame to frame lets it pass 180° and 360° without jumping.
/// </summary>
internal struct PointTurnTracker
{
    public bool HasAxis;
    public Vector3 Axis;
    public float Angle;
}

/// <summary> Nearest ray hit on a triangle list: the first index of the triangle in the list, the distance and the corners' weights. </summary>
internal readonly record struct PointHit(int IndexOffset, float Distance, Vector3 Barycentric);

/// <summary>
/// Math of the point gizmo: which bones follow a point picked on the mesh and by how much, the edit each bone gets when the gizmo moves,
/// who writes mirrored edits, and the picking ray. Only uses System.Numerics so it can be tested without the game. Row vectors, as in
/// <see cref="GizmoMath"/>; <c>Quaternion a * b</c> applies b first.
/// </summary>
internal static class PointEditMath
{
    /// <summary> Default minimum weight of point editing: bones weighted less at the point don't follow it. </summary>
    public const float DefaultMinimumWeight = 0.05f;

    /// <summary> Limits of the minimum weight. </summary>
    public const float MinMinimumWeight = 0f;
    public const float MaxMinimumWeight = 0.5f;

    /// <summary> Smallest turn that counts as turned, radians: the angle of <see cref="GizmoMath"/>'s threshold. </summary>
    private const float MinimumTurn = 2e-5f;

    /// <summary>
    /// The shares of the bones the picked point is weighted to: the most weighted bone follows fully and every other one by its weight
    /// relative to it. Bones weighted under <paramref name="minimumWeight"/> are dropped, unless that would drop every bone not
    /// excluded, then the most weighted of those stays, so a pick is editable whenever a bone that is not excluded is weighted there.
    /// </summary>
    /// <param name="pointWeights"> The picked point's normalised weights by bone id, each bone once. </param>
    /// <param name="excluded"> Per bone id; ids past its end are not excluded. </param>
    public static PointFit WeightShares(ReadOnlySpan<(int Bone, float Weight)> pointWeights, float minimumWeight, ReadOnlySpan<bool> excluded)
    {
        var kept = new List<(int Bone, float Weight)>();
        var leftOut = new List<int>();
        (int Bone, float Weight)? heaviest = null;
        foreach (var (bone, weight) in pointWeights)
        {
            if (!(weight > 0))
                continue;

            var isExcluded = bone >= 0 && bone < excluded.Length && excluded[bone];
            if (!isExcluded && (heaviest is not { } top || weight > top.Weight || (weight == top.Weight && bone < top.Bone)))
                heaviest = (bone, weight);

            if (weight < minimumWeight)
                continue;

            if (isExcluded)
                leftOut.Add(bone);
            else
                kept.Add((bone, weight));
        }

        if (kept.Count == 0 && heaviest is { } fallback)
            kept.Add(fallback);

        var maxWeight = 0f;
        foreach (var (_, weight) in kept)
            maxWeight = Math.Max(maxWeight, weight);

        var factors = new (int Bone, float Factor)[kept.Count];
        var follow = 0f;
        for (var i = 0; i < kept.Count; ++i)
        {
            var (bone, weight) = kept[i];
            var share = weight / maxWeight;
            factors[i] = (bone, share);
            follow += weight * share;
        }

        Array.Sort(factors, (a, b) => b.Factor != a.Factor ? b.Factor.CompareTo(a.Factor) : a.Bone.CompareTo(b.Bone));
        leftOut.Sort();
        return new PointFit(factors, follow, leftOut.ToArray());
    }

    /// <summary>
    /// The gizmo's change from <paramref name="start"/> to <paramref name="current"/>, with the thresholds of <see cref="GizmoMath"/>.
    /// A turn is followed through <paramref name="turn"/>, which starts empty for each drag and is updated by every call.
    /// </summary>
    public static PointGizmoChange Change(PointEditMode mode, in Matrix4x4 start, in Matrix4x4 current, ref PointTurnTracker turn)
    {
        switch (mode)
        {
            case PointEditMode.Rotate:
            {
                var startRotation = GizmoMath.Decompose(start).Rotation;
                var q = Quaternion.Normalize(Quaternion.Multiply(GizmoMath.Decompose(current).Rotation, Quaternion.Inverse(startRotation)));
                var vector = new Vector3(q.X, q.Y, q.Z);
                if (!turn.HasAxis)
                {
                    //the same threshold as GizmoMath.RotatedRotation, about 0.001 degrees
                    if (vector.LengthSquared() < 1e-10f)
                        return new PointGizmoChange(Vector3.Zero, Vector3.UnitY, 0, Vector3.One, false);

                    turn.HasAxis = true;
                    turn.Axis = Vector3.Normalize(vector);
                    turn.Angle = 0;
                }

                turn.Angle = UnwrapAngle(2 * MathF.Atan2(Vector3.Dot(vector, turn.Axis), q.W), turn.Angle);
                var moved = MathF.Abs(turn.Angle) >= MinimumTurn;
                return new PointGizmoChange(Vector3.Zero, turn.Axis, moved ? turn.Angle : 0, Vector3.One, moved);
            }
            case PointEditMode.Scale:
            {
                var ratio = GizmoMath.Decompose(current).RowLengths / GizmoMath.Decompose(start).RowLengths;
                ratio = new Vector3(Snap(ratio.X), Snap(ratio.Y), Snap(ratio.Z));
                return new PointGizmoChange(Vector3.Zero, Vector3.UnitY, 0, ratio, ratio != Vector3.One);

                static float Snap(float value)
                    => MathF.Abs(value - 1) < 1e-6f ? 1 : value;
            }
            default:
            {
                var delta = current.Translation - start.Translation;
                var moved = delta.LengthSquared() >= 1e-12f;
                return new PointGizmoChange(moved ? delta : Vector3.Zero, Vector3.UnitY, 0, Vector3.One, moved);
            }
        }
    }

    /// <summary> <paramref name="angle"/> shifted by whole turns to the value nearest <paramref name="previous"/>. </summary>
    public static float UnwrapAngle(float angle, float previous)
        => angle + 2 * MathF.PI * MathF.Round((previous - angle) / (2 * MathF.PI));

    /// <summary> The model space map a bone with share <paramref name="factor"/> gets, around the picked point: a turn or a per-axis scale. </summary>
    public static Matrix4x4 ShareMap(PointEditMode mode, in PointGizmoChange change, float factor)
        => mode switch
        {
            PointEditMode.Rotate => Matrix4x4.CreateFromQuaternion(ShareTurn(change, factor)),
            PointEditMode.Scale => Matrix4x4.CreateScale(Vector3.One + factor * (change.Ratio - Vector3.One)),
            _ => Matrix4x4.Identity,
        };

    /// <summary> The share <paramref name="factor"/> of the gizmo's turn, along the unwrapped angle, so it never takes the short way back. </summary>
    public static Quaternion ShareTurn(in PointGizmoChange change, float factor)
        => Quaternion.CreateFromAxisAngle(change.Axis, factor * change.Angle);

    /// <summary>
    /// The new edit of one bone with share <paramref name="factor"/> so that its joint and mesh follow the gizmo's change around
    /// <paramref name="point"/> by that share. Computed from the drag start values every time, never accumulated.
    /// </summary>
    /// <param name="startPosition"> The bone's model position at drag start, its edit included. </param>
    /// <param name="startRotation"> The bone's model rotation at drag start, its edit included. </param>
    /// <param name="startEdit"> The edit at drag start, returned unchanged for a zero share or a gizmo that has not really moved. </param>
    public static PointBoneEdit EditBone(PointEditMode mode, in PointGizmoChange change, float factor, Vector3 point, Vector3 startPosition,
        Quaternion startRotation, PointBoneEdit startEdit)
    {
        if (!change.Moved || factor == 0)
            return startEdit;

        var r0 = Quaternion.Normalize(startRotation);
        Vector3 target;
        var rotation = startEdit.Rotation;
        var scaling = startEdit.Scaling;
        var r1 = r0;
        switch (mode)
        {
            case PointEditMode.Rotate:
            {
                var rf = ShareTurn(change, factor);
                target = point + Vector3.Transform(startPosition - point, rf);
                //the game turns by R * qe, R = R0 * inverse(qe0): R * qe1 = Rf * R0
                var qe1 = GizmoMath.FromEulerDegrees(startEdit.Rotation) * Quaternion.Inverse(r0) * rf * r0;
                rotation = GizmoMath.ToEulerDegrees(Quaternion.Normalize(qe1));
                r1 = Quaternion.Normalize(rf * r0);
                break;
            }
            case PointEditMode.Scale:
            {
                var map = ShareMap(mode, change, factor);
                target = point + Vector3.Transform(startPosition - point, map);
                //exact for uniform scale and for bones lined up with the model axes, the nearest per-axis fit otherwise
                scaling = new Vector3(
                    startEdit.Scaling.X * Vector3.TransformNormal(Vector3.Transform(Vector3.UnitX, r0), map).Length(),
                    startEdit.Scaling.Y * Vector3.TransformNormal(Vector3.Transform(Vector3.UnitY, r0), map).Length(),
                    startEdit.Scaling.Z * Vector3.TransformNormal(Vector3.Transform(Vector3.UnitZ, r0), map).Length());
                break;
            }
            default:
                target = startPosition + factor * change.Delta;
                break;
        }

        //the game puts the joint at t + rotate(te, R1) with t = t0 - rotate(te0, R0)
        var translation = Vector3.Transform(target - startPosition + Vector3.Transform(startEdit.Translation, r0), Quaternion.Inverse(r1));
        return new PointBoneEdit(translation, rotation, scaling);
    }

    /// <summary>
    /// Who writes what with Mirror Mode: a bone whose twin is not in the set writes itself and its twin mirrored; of two twins both in
    /// the set, the one with the larger share (tie: the ordinal smaller name) writes both and the other nothing. Bones without a twin,
    /// bones whose twin may not be written (<paramref name="canMirrorTo"/>), and every bone with mirroring off, write only themselves.
    /// </summary>
    /// <param name="canMirrorTo"> False for a twin left out of the point edit, such as one with propagation on, which the mirrored edit would overwrite. </param>
    /// <returns> The bones to write, each with the twin to mirror to, or null. </returns>
    public static List<(string Bone, string? Twin)> MirrorPlan(IReadOnlyList<(string Bone, float Factor, string? Twin)> bones, bool mirroring,
        Func<string, bool> canMirrorTo)
    {
        var factors = new Dictionary<string, float>(bones.Count, StringComparer.Ordinal);
        foreach (var (bone, factor, _) in bones)
            factors.TryAdd(bone, factor);

        var plan = new List<(string Bone, string? Twin)>(bones.Count);
        foreach (var (bone, factor, twin) in bones)
        {
            if (!mirroring || twin == null || !canMirrorTo(twin))
            {
                plan.Add((bone, null));
                continue;
            }

            if (factors.TryGetValue(twin, out var twinFactor)
                && (twinFactor > factor || (twinFactor == factor && string.CompareOrdinal(twin, bone) < 0)))
                continue;

            plan.Add((bone, twin));
        }

        return plan;
    }

    /// <summary>
    /// The ray under a screen point in character model space, for a perspective projection only (<c>projection.M44 == 0</c>). The
    /// screen point is turned back into a view space line through the projection alone, which works for any depth convention, then
    /// into model space by the inverse of <paramref name="modelView"/>, which keeps precision far from the world origin.
    /// </summary>
    /// <param name="modelView"> Model space to view space, the character's world transform times the camera view. </param>
    public static bool TryScreenRay(Vector2 screen, Vector2 origin, Vector2 size, in Matrix4x4 modelView, in Matrix4x4 projection,
        out Vector3 rayOrigin, out Vector3 rayDirection)
    {
        rayOrigin = rayDirection = default;
        if (projection.M44 != 0 || size.X <= 0 || size.Y <= 0 || !Matrix4x4.Invert(modelView, out var toModel))
            return false;

        //the inverse of GizmoMath.Project
        var x = (screen.X - origin.X) / size.X * 2 - 1;
        var y = 1 - (screen.Y - origin.Y) / size.Y * 2;

        //the view space points that land on (x, y) lie on clip.x = x * clip.w and clip.y = y * clip.w: two planes, the ray is their meeting line
        var columnX = new Vector3(projection.M11, projection.M21, projection.M31);
        var columnY = new Vector3(projection.M12, projection.M22, projection.M32);
        var columnW = new Vector3(projection.M14, projection.M24, projection.M34);
        var n1 = columnX - x * columnW;
        var n2 = columnY - y * columnW;
        var c1 = -(projection.M41 - x * projection.M44);
        var c2 = -(projection.M42 - y * projection.M44);

        var direction = Vector3.Cross(n1, n2);
        var n11 = Vector3.Dot(n1, n1);
        var n22 = Vector3.Dot(n2, n2);
        var n12 = Vector3.Dot(n1, n2);
        var determinant = n11 * n22 - n12 * n12;
        if (!(direction.LengthSquared() > 0) || !(determinant > 0))
            return false;

        //in front of the camera clip.w grows
        if (Vector3.Dot(direction, columnW) < 0)
            direction = -direction;

        var viewOrigin = ((c1 * n22 - c2 * n12) * n1 + (c2 * n11 - c1 * n12) * n2) / determinant;
        rayOrigin = Vector3.Transform(viewOrigin, toModel);
        rayDirection = Vector3.Normalize(Vector3.TransformNormal(Vector3.Normalize(direction), toModel));
        return float.IsFinite(rayOrigin.X + rayOrigin.Y + rayOrigin.Z + rayDirection.X + rayDirection.Y + rayDirection.Z);
    }

    /// <summary>
    /// Möller–Trumbore, both faces. False for a miss, a hit behind the origin, a degenerate triangle or a corner that is not finite.
    /// </summary>
    /// <param name="barycentric"> The weights of <paramref name="a"/>, <paramref name="b"/> and <paramref name="c"/> at the hit. </param>
    public static bool RayTriangle(Vector3 rayOrigin, Vector3 rayDirection, Vector3 a, Vector3 b, Vector3 c, out float distance,
        out Vector3 barycentric)
    {
        distance = 0;
        barycentric = default;
        var edge1 = b - a;
        var edge2 = c - a;
        var p = Vector3.Cross(rayDirection, edge2);
        var determinant = Vector3.Dot(edge1, p);

        //relative to the edges, so the millimetre triangles of a face still count; NaN fails every comparison
        var scale = edge1.Length() * edge2.Length() * rayDirection.Length();
        if (!(MathF.Abs(determinant) > 1e-7f * scale))
            return false;

        var inverse = 1 / determinant;
        var s = rayOrigin - a;
        var u = Vector3.Dot(s, p) * inverse;
        if (!(u >= 0 && u <= 1))
            return false;

        var q = Vector3.Cross(s, edge1);
        var v = Vector3.Dot(rayDirection, q) * inverse;
        if (!(v >= 0 && u + v <= 1))
            return false;

        var t = Vector3.Dot(edge2, q) * inverse;
        if (!(t > 0))
            return false;

        distance = t;
        barycentric = new Vector3(1 - u - v, u, v);
        return true;
    }

    /// <summary>
    /// Keeps the nearest hit of the ray on a triangle list in <paramref name="best"/>, if it is nearer than the one already there.
    /// Triangles with an index past <paramref name="positions"/> are skipped.
    /// </summary>
    /// <param name="indexBase"> Added to the index offset of a hit, for a list that is a slice of a bigger one. </param>
    /// <returns> True when <paramref name="best"/> changed. </returns>
    public static bool NearestHit(Vector3 rayOrigin, Vector3 rayDirection, ReadOnlySpan<Vector3> positions, ReadOnlySpan<ushort> indices,
        int indexBase, ref PointHit? best)
    {
        var changed = false;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            if (a >= positions.Length || b >= positions.Length || c >= positions.Length)
                continue;

            if (!RayTriangle(rayOrigin, rayDirection, positions[a], positions[b], positions[c], out var distance, out var barycentric))
                continue;

            if (best is { } hit && hit.Distance <= distance)
                continue;

            best = new PointHit(indexBase + i, distance, barycentric);
            changed = true;
        }

        return changed;
    }
}
