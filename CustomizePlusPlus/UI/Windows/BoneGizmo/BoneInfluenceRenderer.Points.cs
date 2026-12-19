using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using System.Threading.Tasks;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary> What came of a click that picks a point on the preview character. </summary>
internal enum PointPickResult
{
    Hit,
    Miss,

    /// <summary> A worn model or the racial deformer file is still loading, the pick was refused. </summary>
    Loading,
}

/// <summary> The point gizmo's bones by name with their shares, largest first, how much the point follows, and the bones left out. </summary>
internal sealed record PointShares((string Bone, float Factor)[] Bones, float Follow, string[] LeftOut);

/// <summary> The point gizmo's side of the renderer: picking a point on the worn models, following it, and the bone shares from its weights. </summary>
public sealed unsafe partial class BoneInfluenceRenderer
{
    private static readonly Matrix4x4 UnposedJoint = new(
        float.NaN, float.NaN, float.NaN, float.NaN,
        float.NaN, float.NaN, float.NaN, float.NaN,
        float.NaN, float.NaN, float.NaN, float.NaN,
        float.NaN, float.NaN, float.NaN, float.NaN);

    private PointPick? _pick;
    private bool _pickPositionValid;
    private Vector3 _pickPosition;

    //the point gizmo's shares by bone name for the glow, null while the glow shows the target bones
    private IReadOnlyDictionary<string, float>? _glowFactors;
    private int _glowFactorsVersion;

    /// <summary> A point is picked. It is dropped by <see cref="ClearPick"/>, <see cref="Clear"/> and when its model is no longer worn. </summary>
    internal bool HasPick
        => _pick != null;

    /// <summary> Names of the bones the picked point is weighted to, the bones <see cref="SharePick"/> may give a share. </summary>
    internal IReadOnlyList<string> PickBoneNames
        => _pick?.BoneNames ?? [];

    internal void ClearPick()
    {
        _pick = null;
        _pickPositionValid = false;
        _glowFactors = null;
    }

    /// <summary>
    /// Point mode's model upkeep, every frame before anything else of the point gizmo: keeps the worn models loaded, drops the pick
    /// when its model is no longer worn and skins the picked triangle again with this frame's pose for <see cref="TryGetPickPosition"/>.
    /// </summary>
    internal void UpdatePoint(CharacterBase* cBase, ushort objectIndex)
    {
        _pickPositionValid = false;
        if (_disposed || cBase == null || cBase->Skeleton == null)
            return;

        var (isHuman, skeletonRace) = UpdateModelCache(cBase, objectIndex);
        if (_pick is not { } pick)
            return;

        if (!_frameModels.Contains(pick.Entry) || pick.Entry.Model != pick.Model)
        {
            ClearPick();
            return;
        }

        if (isHuman)
            UpdateModelDeformer(pick.Entry, skeletonRace);

        _pickPositionValid = TrySkinPick(pick, out _pickPosition);
    }

    /// <summary> Where the picked point is this frame, in character model space, from the last <see cref="UpdatePoint"/>. </summary>
    internal bool TryGetPickPosition(out Vector3 position)
    {
        position = _pickPosition;
        return _pick != null && _pickPositionValid;
    }

    /// <summary>
    /// Casts the ray (character model space) at the visible mesh of every worn model, skinned with this frame's pose, and keeps the
    /// nearest hit as the pick, with its weights for <see cref="SharePick"/>. A miss keeps the pick there was.
    /// </summary>
    internal PointPickResult PickPoint(CharacterBase* cBase, ushort objectIndex, Vector3 rayOrigin, Vector3 rayDirection)
    {
        if (_disposed || cBase == null || cBase->Skeleton == null)
            return PointPickResult.Miss;

        var (isHuman, skeletonRace) = UpdateModelCache(cBase, objectIndex);

        //a pick is kept, so unlike the dots it would not catch up with a model or deformer that comes in later
        if (_deformerLoad != null)
            return PointPickResult.Loading;

        foreach (var entry in _frameModels)
        {
            if (entry.Model == null && entry.Load != null)
                return PointPickResult.Loading;
        }

        var meshes = new List<PickMesh>();
        var ranges = new List<(int Mesh, int Start, int End)>();
        var vertexTotal = 0;
        foreach (var entry in _frameModels)
        {
            if (entry.Model is not { } model || IsModelSkippedForGlow(entry))
                continue;

            if (isHuman)
                UpdateModelDeformer(entry, skeletonRace);

            var joints = new Matrix4x4[model.BoneNames.Length];
            for (var b = 0; b < joints.Length; ++b)
                joints[b] = TryPickJoint(entry, b, out var joint) ? joint : UnposedJoint;

            foreach (var mesh in model.Meshes)
            {
                if (mesh.ExcludeFromGlow)
                    continue;

                var visible = VisibleVertices(mesh, entry.AttributeMask, out var visibleCount);
                if (visibleCount == 0)
                    continue;

                var positions = new Vector3[mesh.Positions.Length];
                Array.Fill(positions, new Vector3(float.NaN));
                for (var start = 0; start < positions.Length; start += SkinRangeSize)
                    ranges.Add((meshes.Count, start, Math.Min(start + SkinRangeSize, positions.Length)));

                meshes.Add(new PickMesh(entry, model, mesh, joints, visible, positions));
                vertexTotal += visibleCount;
            }
        }

        void SkinPickRange(int index)
        {
            var (meshIndex, start, end) = ranges[index];
            var slot = meshes[meshIndex];
            for (var v = start; v < end; ++v)
            {
                if (slot.Visible[v] && BoneInfluenceMath.Skin(slot.Mesh, v, slot.Joints, out var position)
                    && float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z))
                    slot.Positions[v] = position;
            }
        }

        if (vertexTotal > ParallelSkinningThreshold)
        {
            Parallel.For(0, ranges.Count, SkinPickRange);
        }
        else
        {
            for (var i = 0; i < ranges.Count; ++i)
                SkinPickRange(i);
        }

        PointHit? best = null;
        var bestMesh = -1;
        for (var m = 0; m < meshes.Count; ++m)
        {
            var slot = meshes[m];
            for (var s = 0; s < slot.Mesh.Submeshes.Length; ++s)
            {
                var submesh = slot.Mesh.Submeshes[s];
                if (!BoneInfluenceMath.IsSubmeshVisible(submesh.AttributeMask, slot.Entry.AttributeMask))
                    continue;

                var start = Math.Clamp(submesh.Start, 0, slot.Mesh.Indices.Length);
                var end = Math.Clamp(submesh.Start + submesh.Count, start, slot.Mesh.Indices.Length);
                if (PointEditMath.NearestHit(rayOrigin, rayDirection, slot.Positions, slot.Mesh.Indices.AsSpan(start, end - start), start, ref best))
                    bestMesh = m;
            }
        }

        if (best is not { } hit)
            return PointPickResult.Miss;

        _pick = BuildPick(meshes[bestMesh], hit, rayOrigin + hit.Distance * rayDirection);
        _pickPosition = _pick.Point;
        _pickPositionValid = true;
        return PointPickResult.Hit;
    }

    /// <summary> The bone shares from the picked point's weights, see <see cref="PointEditMath.WeightShares"/>. Null without a pick. </summary>
    /// <param name="isExcluded"> Bones that may not get a share; those weighted at least <paramref name="minimumWeight"/> come back as left out. </param>
    internal PointShares? SharePick(float minimumWeight, Func<string, bool> isExcluded)
    {
        if (_pick is not { } pick)
            return null;

        var excluded = new bool[pick.BoneNames.Count];
        for (var i = 0; i < excluded.Length; ++i)
            excluded[i] = isExcluded(pick.BoneNames[i]);

        var fit = PointEditMath.WeightShares(pick.PointWeights, minimumWeight, excluded);
        return new PointShares(
            fit.Factors.Select(f => (pick.BoneNames[f.Bone], f.Factor)).ToArray(),
            fit.Follow,
            fit.LeftOut.Select(b => pick.BoneNames[b]).ToArray());
    }

    /// <summary> Keeps the worn models loaded and draws the glow of the point gizmo's shares, if any. </summary>
    /// <param name="factorsVersion"> Changes whenever <paramref name="factors"/> does, so the glow is worked out again only then. </param>
    internal void DrawPointGlow(CharacterBase* cBase, ushort objectIndex, IReadOnlyDictionary<string, float> factors, int factorsVersion,
        in Matrix4x4 toView, in Matrix4x4 toClip, Vector2 origin, Vector2 size)
    {
        if (_disposed || !_configuration.EditorConfiguration.HighlightBoneInfluence || cBase == null || cBase->Skeleton == null)
            return;

        var (isHuman, skeletonRace) = UpdateModelCache(cBase, objectIndex);
        if (factors.Count == 0)
            return;

        _glowFactors = factors;
        _glowFactorsVersion = factorsVersion;
        DrawGlowingModels(isHuman, skeletonRace, toView, toClip, origin, size);
    }

    /// <summary> The pick, with the picked point's weights by bone name, blended from the triangle's corners. </summary>
    private static PointPick BuildPick(PickMesh hitMesh, PointHit hit, Vector3 point)
    {
        var boneIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var boneNames = new List<string>();
        var scratch = new List<(int Bone, float Weight)>();

        var indices = hitMesh.Mesh.Indices;
        int a = indices[hit.IndexOffset], b = indices[hit.IndexOffset + 1], c = indices[hit.IndexOffset + 2];
        var pointWeights = new List<(int Bone, float Weight)>();
        Span<int> corners = [a, b, c];
        for (var corner = 0; corner < 3; ++corner)
        {
            var share = hit.Barycentric[corner];
            NormalisedWeights(hitMesh, corners[corner], boneIds, boneNames, scratch);
            foreach (var (bone, weight) in scratch)
                AddWeight(pointWeights, bone, share * weight);
        }

        return new PointPick(hitMesh.Entry, hitMesh.Model, hitMesh.Mesh, a, b, c, hit.Barycentric, point, boneNames, pointWeights.ToArray());
    }

    /// <summary>
    /// The vertex's weights by bone id, normalised over all of its weights like the skinning, two influences of the same bone merged.
    /// Influences without a bone have no id and are left out.
    /// </summary>
    private static void NormalisedWeights(PickMesh slot, int vertex, Dictionary<string, int> boneIds, List<string> boneNames,
        List<(int Bone, float Weight)> result)
    {
        result.Clear();
        var mesh = slot.Mesh;
        var stride = mesh.InfluenceCount;
        var total = 0f;
        for (var i = vertex * stride; i < (vertex + 1) * stride; ++i)
            total += mesh.Weights[i];

        if (total <= 0)
            return;

        for (var i = vertex * stride; i < (vertex + 1) * stride; ++i)
        {
            var bone = mesh.Bones[i];
            if (mesh.Weights[i] == 0 || bone < 0 || bone >= slot.Model.BoneNames.Length)
                continue;

            var name = slot.Model.BoneNames[bone];
            if (!boneIds.TryGetValue(name, out var id))
            {
                id = boneNames.Count;
                boneIds[name] = id;
                boneNames.Add(name);
            }

            AddWeight(result, id, mesh.Weights[i] / total);
        }
    }

    /// <summary> Adds a weight to the bone's entry, or a new entry; a plain loop, the lists are a vertex's few influences. </summary>
    private static void AddWeight(List<(int Bone, float Weight)> weights, int bone, float weight)
    {
        for (var i = 0; i < weights.Count; ++i)
        {
            if (weights[i].Bone == bone)
            {
                weights[i] = (bone, weights[i].Weight + weight);
                return;
            }
        }

        weights.Add((bone, weight));
    }

    /// <summary> Per mesh vertex, whether a triangle of a submesh drawn with the model's enabled attributes uses it. </summary>
    private static bool[] VisibleVertices(InfluenceMesh mesh, uint attributeMask, out int count)
    {
        var vertexCount = mesh.Positions.Length;
        var visible = new bool[vertexCount];
        count = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (!BoneInfluenceMath.IsSubmeshVisible(submesh.AttributeMask, attributeMask))
                continue;

            var end = Math.Min(submesh.Start + submesh.Count, mesh.Indices.Length);
            for (var i = Math.Max(submesh.Start, 0); i < end; ++i)
            {
                int vertex = mesh.Indices[i];
                if (vertex < vertexCount && !visible[vertex])
                {
                    visible[vertex] = true;
                    ++count;
                }
            }
        }

        return visible;
    }

    /// <summary>
    /// The skinning joint of one model bone this frame: identity for a bone the skeleton does not have, as <see cref="BoneInfluenceMath.Skin"/>
    /// treats it; false when the skeleton has the bone but its pose can't be read.
    /// </summary>
    private bool TryPickJoint(ModelEntry entry, int boneIndex, out Matrix4x4 joint)
    {
        if (!_skeletonBones.TryGetValue(entry.Model!.BoneNames[boneIndex], out var bone))
        {
            joint = Matrix4x4.Identity;
            return true;
        }

        if (!TryGetPose(bone, out var pose))
        {
            joint = default;
            return false;
        }

        var deformer = entry.Deformers != null && boneIndex < entry.Deformers.Length ? entry.Deformers[boneIndex] : Matrix4x4.Identity;
        joint = BoneInfluenceMath.Joint(deformer, bone.InverseBind, pose);
        return true;
    }

    /// <summary> Skins the three corners of the picked triangle with this frame's pose and blends them at the picked spot. </summary>
    private bool TrySkinPick(PointPick pick, out Vector3 position)
    {
        position = default;
        var mesh = pick.Mesh;
        Span<int> corners = [pick.A, pick.B, pick.C];
        foreach (var vertex in corners)
        {
            for (var i = vertex * mesh.InfluenceCount; i < (vertex + 1) * mesh.InfluenceCount; ++i)
            {
                var bone = mesh.Bones[i];
                if (mesh.Weights[i] == 0 || bone < 0 || bone >= pick.Joints.Length)
                    continue;

                if (!TryPickJoint(pick.Entry, bone, out pick.Joints[bone]))
                    return false;
            }
        }

        for (var corner = 0; corner < 3; ++corner)
        {
            if (!BoneInfluenceMath.Skin(mesh, corners[corner], pick.Joints, out var skinned))
                return false;

            position += pick.Barycentric[corner] * skinned;
        }

        return float.IsFinite(position.X) && float.IsFinite(position.Y) && float.IsFinite(position.Z);
    }

    /// <summary> One mesh of a worn model while picking: its joints this frame, visible vertices and skinned positions (NaN where not skinned). </summary>
    private sealed record PickMesh(ModelEntry Entry, InfluenceModel Model, InfluenceMesh Mesh, Matrix4x4[] Joints, bool[] Visible,
        Vector3[] Positions);

    /// <summary>
    /// The picked spot: the triangle (mesh vertices <see cref="A"/>, <see cref="B"/>, <see cref="C"/>) and its weights there, and the
    /// point's weights by bone id (<see cref="BoneNames"/>) for <see cref="PointEditMath.WeightShares"/>.
    /// </summary>
    private sealed class PointPick(ModelEntry entry, InfluenceModel model, InfluenceMesh mesh, int a, int b, int c, Vector3 barycentric,
        Vector3 point, List<string> boneNames, (int Bone, float Weight)[] pointWeights)
    {
        public ModelEntry Entry { get; } = entry;
        public InfluenceModel Model { get; } = model;
        public InfluenceMesh Mesh { get; } = mesh;
        public int A { get; } = a;
        public int B { get; } = b;
        public int C { get; } = c;
        public Vector3 Barycentric { get; } = barycentric;

        /// <summary> Where the ray hit, in character model space at pick time. </summary>
        public Vector3 Point { get; } = point;

        public List<string> BoneNames { get; } = boneNames;
        public (int Bone, float Weight)[] PointWeights { get; } = pointWeights;

        /// <summary> Per model bone, only the picked triangle's bones are filled each frame. </summary>
        public Matrix4x4[] Joints { get; } = new Matrix4x4[model.BoneNames.Length];
    }
}
