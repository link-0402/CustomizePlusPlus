using System.Numerics;
using System.Runtime.InteropServices;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// How a bone and one partner bone share the vertices of part of a mesh, with a_b and a_k the vertices' weights to the two bones
/// shared out by each vertex's total weight. The partner is the bone itself too.
/// </summary>
/// <param name="Bone"> Index into the model's bone names. </param>
/// <param name="Partner"> Index into the model's bone names, -1 for weight that has no bone (blend index past the bone table). </param>
/// <param name="WeightedPosition"> Sum of a_b · a_k · bind position. </param>
/// <param name="Weight"> Sum of a_b · a_k; over all partners of a bone this adds up to Σ a_b, where a vertex wholly weighted to the bone counts 1. </param>
internal readonly record struct BonePairSum(short Bone, short Partner, Vector3 WeightedPosition, float Weight);

/// <summary>
/// Math for placing the overlay's bone dots at the centre of the mesh weighted to each bone instead of on the joint. The centre of
/// bone b is the a_b-weighted average of the skinned vertices: Σ_i a_ib · Σ_k a_ik · T_k(p_i) / Σ_i a_ib, which regroups into
/// Σ_k T_k(S_bk) / Σ_k W_bk with the pair sums of <see cref="BonePairSum"/>, so it is exact under any joints and needs no
/// per-vertex work per frame. Only uses System.Numerics and the plain mesh types so it can be tested without the game.
/// Matrices are row-vector.
/// </summary>
internal static class BoneWeightCentreMath
{
    /// <summary> A bone with less weight than this many vertices' worth over the visible worn models has no centre; its dot stays on the joint. </summary>
    public const float MinimumWeight = 4f;

    /// <inheritdoc cref="SubmeshSums(ReadOnlySpan{Vector3},int,ReadOnlySpan{short},ReadOnlySpan{byte},ReadOnlySpan{ushort},ReadOnlySpan{InfluenceSubmesh},int)"/>
    public static BonePairSum[][] SubmeshSums(InfluenceMesh mesh)
    {
        var boneCount = 0;
        foreach (var bone in mesh.Bones)
            boneCount = Math.Max(boneCount, bone + 1);

        return SubmeshSums(mesh.Positions, mesh.InfluenceCount, mesh.Bones, mesh.Weights, mesh.Indices, mesh.Submeshes, boneCount);
    }

    /// <summary>
    /// Per submesh, the pair sums of every bone over the vertices it draws, sorted by bone, then partner. A vertex counts once per
    /// submesh that uses it. Weight to a bone index outside the model's bones stays in the vertex's total, like
    /// <see cref="BoneInfluenceMath.Skin"/>, and goes to partner -1.
    /// </summary>
    /// <param name="bones"> Per vertex <paramref name="influenceCount"/> model bone indices, -1 for none. </param>
    /// <param name="weights"> Per vertex <paramref name="influenceCount"/> weights. </param>
    /// <param name="boneCount"> Bones at or past this index count as having no bone. </param>
    public static BonePairSum[][] SubmeshSums(ReadOnlySpan<Vector3> positions, int influenceCount, ReadOnlySpan<short> bones,
        ReadOnlySpan<byte> weights, ReadOnlySpan<ushort> indices, ReadOnlySpan<InfluenceSubmesh> submeshes, int boneCount)
    {
        var result = new BonePairSum[submeshes.Length][];
        var vertexCount = Math.Min(positions.Length, influenceCount > 0 ? Math.Min(bones.Length, weights.Length) / influenceCount : 0);
        //the submesh (plus one) that last counted each vertex
        var countedIn = new int[vertexCount];
        var vertexBones = new short[Math.Max(influenceCount, 0)];
        var vertexShares = new float[Math.Max(influenceCount, 0)];
        var pairs = new Dictionary<(short Bone, short Partner), (Vector3 Position, float Weight)>();

        for (var s = 0; s < submeshes.Length; ++s)
        {
            pairs.Clear();
            var submesh = submeshes[s];
            var end = Math.Min((long)submesh.Start + submesh.Count, indices.Length);
            for (var i = Math.Max(submesh.Start, 0); i < end; ++i)
            {
                int vertex = indices[i];
                if (vertex >= vertexCount || countedIn[vertex] == s + 1)
                    continue;

                countedIn[vertex] = s + 1;
                var count = VertexShares(vertex, influenceCount, bones, weights, boneCount, vertexBones, vertexShares);
                var position = positions[vertex];
                for (var x = 0; x < count; ++x)
                {
                    if (vertexBones[x] < 0)
                        continue;

                    for (var y = 0; y < count; ++y)
                    {
                        var share = vertexShares[x] * vertexShares[y];
                        ref var pair = ref CollectionsMarshal.GetValueRefOrAddDefault(pairs, (vertexBones[x], vertexBones[y]), out _);
                        pair.Position += share * position;
                        pair.Weight += share;
                    }
                }
            }

            result[s] = Sorted(pairs);
        }

        return result;
    }

    /// <summary> The vertex's distinct bones and their share of its total weight; bones outside the model merge into -1. </summary>
    private static int VertexShares(int vertex, int influenceCount, ReadOnlySpan<short> bones, ReadOnlySpan<byte> weights, int boneCount,
        Span<short> vertexBones, Span<float> vertexShares)
    {
        var total = 0;
        for (var w = vertex * influenceCount; w < (vertex + 1) * influenceCount; ++w)
            total += weights[w];

        var count = 0;
        if (total == 0)
            return 0;

        for (var w = vertex * influenceCount; w < (vertex + 1) * influenceCount; ++w)
        {
            if (weights[w] == 0)
                continue;

            var bone = bones[w] >= 0 && bones[w] < boneCount ? bones[w] : (short)-1;
            var share = (float)weights[w] / total;
            var at = vertexBones[..count].IndexOf(bone);
            if (at >= 0)
            {
                vertexShares[at] += share;
            }
            else
            {
                vertexBones[count] = bone;
                vertexShares[count++] = share;
            }
        }

        return count;
    }

    /// <summary>
    /// Adds up the pair sums of the submeshes the game draws with <paramref name="enabledAttributeMask"/>, sorted by bone, then
    /// partner. Meshes without sums for every submesh are left out.
    /// </summary>
    public static BonePairSum[] VisibleSums(ReadOnlySpan<InfluenceMesh> meshes, uint enabledAttributeMask)
    {
        var pairs = new Dictionary<(short Bone, short Partner), (Vector3 Position, float Weight)>();
        foreach (var mesh in meshes)
        {
            if (mesh.SubmeshBonePairs.Length != mesh.Submeshes.Length)
                continue;

            for (var s = 0; s < mesh.Submeshes.Length; ++s)
            {
                if (!BoneInfluenceMath.IsSubmeshVisible(mesh.Submeshes[s].AttributeMask, enabledAttributeMask))
                    continue;

                foreach (var sum in mesh.SubmeshBonePairs[s])
                {
                    ref var pair = ref CollectionsMarshal.GetValueRefOrAddDefault(pairs, (sum.Bone, sum.Partner), out _);
                    pair.Position += sum.WeightedPosition;
                    pair.Weight += sum.Weight;
                }
            }
        }

        return Sorted(pairs);
    }

    /// <summary>
    /// Where each bone's pairs are in pairs sorted by bone (as <see cref="VisibleSums"/> gives them). Bones outside
    /// 0 to <paramref name="boneCount"/> - 1 are left out.
    /// </summary>
    /// <param name="groups"> Cleared, then receives each bone with the start and length of its pairs. </param>
    public static void BoneGroups(ReadOnlySpan<BonePairSum> sortedPairs, int boneCount, List<(short Bone, int Start, int Count)> groups)
    {
        groups.Clear();
        for (var start = 0; start < sortedPairs.Length;)
        {
            var bone = sortedPairs[start].Bone;
            var end = start + 1;
            while (end < sortedPairs.Length && sortedPairs[end].Bone == bone)
                ++end;

            if (bone >= 0 && bone < boneCount)
                groups.Add((bone, start, end - start));
            start = end;
        }
    }

    private static BonePairSum[] Sorted(Dictionary<(short Bone, short Partner), (Vector3 Position, float Weight)> pairs)
    {
        var result = new BonePairSum[pairs.Count];
        var i = 0;
        foreach (var ((bone, partner), (position, weight)) in pairs)
            result[i++] = new BonePairSum(bone, partner, position, weight);

        Array.Sort(result, static (a, b) => a.Bone != b.Bone ? a.Bone.CompareTo(b.Bone) : a.Partner.CompareTo(b.Partner));
        return result;
    }

    /// <summary>
    /// Adds one model's part of a bone's centre to a running total over models: each partner's joint applied to the pair's centre,
    /// weighted by the pair's weight. A partner outside <paramref name="joints"/> or -1 stays where the model puts it, like
    /// <see cref="BoneInfluenceMath.Skin"/>.
    /// </summary>
    /// <param name="bonePairs"> The pair sums of one bone. </param>
    /// <param name="joints"> Indexed by the model's bone list; only the partners of <paramref name="bonePairs"/> are read. </param>
    public static void AddBone(ReadOnlySpan<BonePairSum> bonePairs, ReadOnlySpan<Matrix4x4> joints, ref Vector3 weightedSum, ref float totalWeight)
    {
        foreach (var pair in bonePairs)
        {
            var joint = pair.Partner >= 0 && pair.Partner < joints.Length ? joints[pair.Partner] : Matrix4x4.Identity;
            AddPosed(ref weightedSum, ref totalWeight, pair.WeightedPosition, pair.Weight, joint);
        }
    }

    /// <summary>
    /// Poses a weighted bind-space sum with a joint and adds it to a running total. The centre is posed, not the weighted sum, so the
    /// joint's translation counts once per unit of weight.
    /// </summary>
    public static void AddPosed(ref Vector3 weightedSum, ref float totalWeight, Vector3 weightedBindPosition, float weight, in Matrix4x4 joint)
    {
        if (!(weight > 0))
            return;

        var posed = Vector3.Transform(weightedBindPosition / weight, joint);
        weightedSum += posed * weight;
        totalWeight += weight;
    }

    /// <summary>
    /// The descendants of <paramref name="bone"/> (children, their children and so on) it reaches without passing through a shown
    /// bone, each once and without the bone itself, in breadth-first order: the hidden bones it is the nearest shown ancestor of.
    /// A shown descendant is neither listed nor entered, so its subtree is left to its own dot. A cycle or a bone listed as its own
    /// child can't make it loop.
    /// </summary>
    /// <param name="isShown"> Whether a bone has its own dot; null when none of the descendants has. </param>
    public static List<string> Descendants(string bone, Func<string, IEnumerable<string>> childNames, Func<string, bool>? isShown = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { bone };
        var queue = new Queue<string>();
        queue.Enqueue(bone);
        while (queue.Count > 0)
        {
            foreach (var child in childNames(queue.Dequeue()))
            {
                if (!seen.Add(child) || isShown?.Invoke(child) == true)
                    continue;

                result.Add(child);
                queue.Enqueue(child);
            }
        }

        return result;
    }

    /// <summary>
    /// The centre of a bone's dot. A bone with at least <see cref="MinimumWeight"/> of its own uses its own weight only. A bone with
    /// less, such as a parent whose mesh is weighted to its children, uses its own weight together with that of the descendants
    /// <paramref name="descendants"/> lists. False when even that stays below the threshold, or when a bone whose sums would be used
    /// couldn't be posed this frame.
    /// </summary>
    /// <param name="sums"> Per bone, the running total over every worn model (<see cref="AddBone"/>). </param>
    /// <param name="unposed"> Bones whose total is incomplete because a partner's pose couldn't be read this frame. </param>
    /// <param name="descendants">
    /// Only asked for when the bone's own weight is too low. Should leave out shown bones and their subtrees (<see cref="Descendants"/>
    /// with the shown bones), so a parent's dot never lands on a shown child's.
    /// </param>
    public static bool TryCentreWithDescendants(string bone, IReadOnlyDictionary<string, (Vector3 WeightedPosition, float Weight)> sums,
        IReadOnlySet<string> unposed, Func<string, IReadOnlyList<string>> descendants, out Vector3 centre)
    {
        centre = default;
        if (unposed.Contains(bone))
            return false;

        var (sum, weight) = sums.GetValueOrDefault(bone);
        if (weight >= MinimumWeight)
            return TryCentre(sum, weight, out centre);

        foreach (var descendant in descendants(bone))
        {
            if (unposed.Contains(descendant))
                return false;

            if (!sums.TryGetValue(descendant, out var part))
                continue;

            sum += part.WeightedPosition;
            weight += part.Weight;
        }

        return TryCentre(sum, weight, out centre);
    }

    /// <summary> The centre of a running total; false below <see cref="MinimumWeight"/> or when it is not finite. </summary>
    public static bool TryCentre(Vector3 weightedSum, float totalWeight, out Vector3 centre)
    {
        centre = default;
        if (!(totalWeight >= MinimumWeight))
            return false;

        var result = weightedSum / totalWeight;
        if (!float.IsFinite(result.X) || !float.IsFinite(result.Y) || !float.IsFinite(result.Z))
            return false;

        centre = result;
        return true;
    }
}
