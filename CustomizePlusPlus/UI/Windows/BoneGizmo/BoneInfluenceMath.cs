using System.Numerics;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Math for the bone influence glow: which bones count, how much each vertex glows, which triangles to draw and how to pose them.
/// Only uses System.Numerics and the plain mesh types so it can be tested without the game. Matrices are row-vector (System.Numerics layout).
/// </summary>
internal static class BoneInfluenceMath
{
    /// <summary> Triangles with every corner below this glow weight are left out. </summary>
    public const float MinimumGlow = 0.02f;

    /// <summary> Default glow colour, a light blue that stands out on skin and stays apart from the gizmo's axis colours. Alpha is the strength. </summary>
    public static readonly Vector4 DefaultColor = new(0.45f, 0.8f, 1f, 0.8f);

    /// <summary> The yellow the glow first shipped with; it barely showed on skin. </summary>
    public static readonly Vector4 FirstDefaultColor = new(1f, 0.82f, 0.45f, 0.35f);

    /// <summary> The light blue at 0.35 strength that followed; still too faint to see. </summary>
    public static readonly Vector4 SecondDefaultColor = new(0.45f, 0.8f, 1f, 0.35f);

    /// <summary> Seconds from one pulse peak to the next. </summary>
    public const float PulsePeriod = 1.4f;

    /// <summary> Share of the colour's strength left at the bottom of a pulse. </summary>
    public const float PulseLow = 0.55f;

    /// <summary> How far the colour goes towards white at the top of a pulse. </summary>
    public const float PulseWhiten = 0.35f;

    /// <summary> A saved colour that is still an earlier default becomes the current default, any other colour is kept. </summary>
    public static Vector4 ReplaceOldDefaultColor(Vector4 saved)
        => Vector4.DistanceSquared(saved, FirstDefaultColor) < 1e-6f || Vector4.DistanceSquared(saved, SecondDefaultColor) < 1e-6f
            ? DefaultColor
            : saved;

    /// <summary>
    /// The glow colour at <paramref name="seconds"/>: the strength swings between <see cref="PulseLow"/> of the colour's alpha and the
    /// full alpha, and the colour brightens towards white as it peaks. The peak is at whole multiples of <see cref="PulsePeriod"/>.
    /// </summary>
    public static Vector4 PulseColor(Vector4 color, double seconds)
    {
        var phase = (float)(0.5 + 0.5 * Math.Cos(2 * Math.PI * seconds / PulsePeriod));
        var rgb = Vector3.Lerp(new Vector3(color.X, color.Y, color.Z), Vector3.One, PulseWhiten * phase);
        var alpha = color.W * (PulseLow + (1 - PulseLow) * phase);
        return Vector4.Clamp(new Vector4(rgb, alpha), Vector4.Zero, Vector4.One);
    }

    /// <summary>
    /// The bones whose skinned area glows for <paramref name="boneName"/>: the bone, its twin when mirroring applies,
    /// and all descendants of each of those that propagates its transform. The main root bone gives no bones.
    /// </summary>
    /// <param name="twinName"> The bone's mirror image, null if it has none. </param>
    /// <param name="mirrorMode"> Mirror Mode; it only applies together with Show Live Bones, as in the editor. </param>
    /// <param name="propagates"> Whether the edited template has any propagation enabled on the named bone. </param>
    /// <param name="childNames"> Names of the bone's children, over every partial skeleton that has a bone of that name. </param>
    public static HashSet<string> TargetBones(string boneName, string? twinName, bool mirrorMode, bool showLiveBones, bool isMainRoot,
        Func<string, bool> propagates, Func<string, IEnumerable<string>> childNames)
    {
        var result = new HashSet<string>();
        if (isMainRoot)
            return result;

        result.Add(boneName);
        AddDescendants(boneName);

        if (twinName != null && mirrorMode && showLiveBones)
        {
            result.Add(twinName);
            AddDescendants(twinName);
        }

        return result;

        void AddDescendants(string name)
        {
            if (!propagates(name))
                return;

            var queue = new Queue<string>();
            queue.Enqueue(name);
            var visited = new HashSet<string> { name };
            while (queue.Count > 0)
            {
                foreach (var child in childNames(queue.Dequeue()))
                {
                    if (!visited.Add(child))
                        continue;

                    result.Add(child);
                    queue.Enqueue(child);
                }
            }
        }
    }

    /// <summary>
    /// Per vertex, the share of its weight that goes to the target bones, each bone's weight counted by its factor, clamped to 1.
    /// A target bone has factor 1, the point gizmo's bones their share. Vertices without weights get 0.
    /// </summary>
    /// <param name="boneFactors"> Indexed by the model's bone list; bones past its end count 0. </param>
    public static float[] GlowWeights(InfluenceMesh mesh, ReadOnlySpan<float> boneFactors)
    {
        var glow = new float[mesh.Positions.Length];
        GlowWeights(mesh, boneFactors, glow);
        return glow;
    }

    /// <inheritdoc cref="GlowWeights(InfluenceMesh,ReadOnlySpan{float})"/>
    /// <param name="glow"> Receives one weight per vertex, at least as long as the mesh's vertex count. </param>
    public static void GlowWeights(InfluenceMesh mesh, ReadOnlySpan<float> boneFactors, Span<float> glow)
    {
        var count = mesh.Positions.Length;
        var stride = mesh.InfluenceCount;
        for (var v = 0; v < count; ++v)
        {
            var total = 0;
            var target = 0f;
            for (var i = v * stride; i < (v + 1) * stride; ++i)
            {
                int weight = mesh.Weights[i];
                if (weight == 0)
                    continue;

                total += weight;
                var bone = mesh.Bones[i];
                if (bone >= 0 && bone < boneFactors.Length)
                    target += weight * boneFactors[bone];
            }

            glow[v] = total == 0 ? 0 : MathF.Min(1, target / total);
        }
    }

    /// <summary> The game draws a submesh only when every attribute it is tagged with is enabled on the model. </summary>
    public static bool IsSubmeshVisible(uint submeshAttributeMask, uint enabledAttributeMask)
        => (submeshAttributeMask & ~enabledAttributeMask) == 0;

    /// <summary>
    /// The triangles of visible submeshes that have any corner with glow at least <see cref="MinimumGlow"/>, as indices into the
    /// returned compact vertex list. Triangles pointing outside the mesh are skipped.
    /// </summary>
    /// <param name="submeshVisible"> Indexed like <see cref="InfluenceMesh.Submeshes"/>; submeshes past its end are visible. </param>
    public static InfluenceSelection SelectTriangles(InfluenceMesh mesh, float[] glow, ReadOnlySpan<bool> submeshVisible)
    {
        var vertices = new List<int>();
        var triangles = new List<int>();
        SelectTriangles(mesh, glow, submeshVisible, new int[mesh.Positions.Length], vertices, triangles);
        return new InfluenceSelection(vertices.ToArray(), triangles.ToArray());
    }

    /// <inheritdoc cref="SelectTriangles(InfluenceMesh,float[],ReadOnlySpan{bool})"/>
    /// <param name="compactIndex"> Scratch space, at least as long as the mesh's vertex count. </param>
    /// <param name="vertices"> Cleared, then receives the mesh vertex of each compact vertex. </param>
    /// <param name="triangles"> Cleared, then receives three compact indices per triangle. </param>
    public static void SelectTriangles(InfluenceMesh mesh, ReadOnlySpan<float> glow, ReadOnlySpan<bool> submeshVisible, Span<int> compactIndex,
        List<int> vertices, List<int> triangles)
    {
        var vertexCount = mesh.Positions.Length;
        compactIndex[..vertexCount].Fill(-1);
        vertices.Clear();
        triangles.Clear();

        for (var s = 0; s < mesh.Submeshes.Length; ++s)
        {
            if (s < submeshVisible.Length && !submeshVisible[s])
                continue;

            var submesh = mesh.Submeshes[s];
            var end = Math.Min(submesh.Start + submesh.Count, mesh.Indices.Length);
            for (var i = submesh.Start; i + 2 < end; i += 3)
            {
                int a = mesh.Indices[i], b = mesh.Indices[i + 1], c = mesh.Indices[i + 2];
                if (a >= vertexCount || b >= vertexCount || c >= vertexCount)
                    continue;

                if (glow[a] < MinimumGlow && glow[b] < MinimumGlow && glow[c] < MinimumGlow)
                    continue;

                triangles.Add(Compact(a, compactIndex, vertices));
                triangles.Add(Compact(b, compactIndex, vertices));
                triangles.Add(Compact(c, compactIndex, vertices));
            }
        }

        static int Compact(int vertex, Span<int> compactIndex, List<int> vertices)
        {
            if (compactIndex[vertex] < 0)
            {
                compactIndex[vertex] = vertices.Count;
                vertices.Add(vertex);
            }

            return compactIndex[vertex];
        }
    }

    /// <summary>
    /// Composes a racial deformer chain per bone. Each entry moves its parent race's shape onto its own race, so the entries are
    /// applied oldest race first: with row vectors the result is entry(0) * entry(1) * ... A bone an entry does not list is identity for that step.
    /// </summary>
    /// <param name="oldestFirst"> Per race, bone name to row-vector matrix, starting with the race right after the model's. </param>
    public static Dictionary<string, Matrix4x4> ComposeDeformerChain(IReadOnlyList<IReadOnlyDictionary<string, Matrix4x4>> oldestFirst)
    {
        var result = new Dictionary<string, Matrix4x4>();
        foreach (var entry in oldestFirst)
        {
            foreach (var name in entry.Keys)
                result.TryAdd(name, Matrix4x4.Identity);
        }

        foreach (var name in result.Keys.ToList())
        {
            var matrix = Matrix4x4.Identity;
            foreach (var entry in oldestFirst)
            {
                if (entry.TryGetValue(name, out var step))
                    matrix *= step;
            }

            result[name] = matrix;
        }

        return result;
    }

    /// <summary>
    /// The constants that turn a depth buffer value d back into the clip-space w (the view distance for the game's projection):
    /// w = <paramref name="a"/> / (d - <paramref name="b"/>). With row vectors clip.z = z * M33 + M43 and clip.w = z * M34, so
    /// a = M43 and b = M33 / M34. For a reversed-Z projection with an infinite far plane (M33 = 0, M34 = -1, M43 = near) that is near / d.
    /// False for a projection whose depth cannot be turned back, such as an orthographic one.
    /// </summary>
    public static bool DepthLinearisation(in Matrix4x4 projection, out float a, out float b)
    {
        a = projection.M43;
        b = projection.M34 != 0 ? projection.M33 / projection.M34 : 0;
        return projection.M34 != 0 && a != 0 && float.IsFinite(a) && float.IsFinite(b);
    }

    /// <summary> Scale, then rotation, then translation, as Havok's QsTransform applies them. </summary>
    public static Matrix4x4 TransformMatrix(Vector3 translation, Quaternion rotation, Vector3 scale)
        => Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);

    /// <summary> Chains local transforms into model space. Parents must come before their children, as in a Havok skeleton. </summary>
    public static Matrix4x4[] ModelSpace(ReadOnlySpan<Matrix4x4> local, ReadOnlySpan<short> parents)
    {
        var model = new Matrix4x4[local.Length];
        for (var i = 0; i < local.Length; ++i)
        {
            var parent = i < parents.Length ? parents[i] : (short)-1;
            model[i] = parent >= 0 && parent < i ? local[i] * model[parent] : local[i];
        }

        return model;
    }

    /// <summary> The skinning matrix of one bone: the racial deformer acts on the bind-space vertex, then the inverse bind, then the pose. </summary>
    public static Matrix4x4 Joint(in Matrix4x4 deformer, in Matrix4x4 inverseBind, in Matrix4x4 pose)
        => deformer * inverseBind * pose;

    /// <summary>
    /// The normal skinning matrix for <paramref name="joint"/>: the inverse-transpose of its upper-left 3x3 so normals stay perpendicular
    /// to surfaces under non-uniform bone scaling. Falls back to the linear 3x3 if singular.
    /// </summary>
    public static Matrix4x4 NormalJoint(in Matrix4x4 joint)
    {
        var linear = new Matrix4x4(
            joint.M11, joint.M12, joint.M13, 0,
            joint.M21, joint.M22, joint.M23, 0,
            joint.M31, joint.M32, joint.M33, 0,
            0, 0, 0, 1);
        if (!Matrix4x4.Invert(linear, out var inverse))
            return linear;

        return Matrix4x4.Transpose(inverse);
    }

    /// <summary> Linear blend skinning of vertex <paramref name="vertex"/>. False for a vertex without weights. </summary>
    /// <param name="joints"> Indexed by the model's bone list; bones that are not in the skeleton should hold identity. </param>
    public static bool Skin(InfluenceMesh mesh, int vertex, ReadOnlySpan<Matrix4x4> joints, out Vector3 result)
        => Skin(mesh, vertex, joints, ReadOnlySpan<Matrix4x4>.Empty, out result, out _);

    /// <summary>
    /// Linear blend skinning of vertex <paramref name="vertex"/>'s position and normal. False for a vertex without weights.
    /// Outputs <see cref="Vector3.Zero"/> for <paramref name="normal"/> when the mesh has no normals or the skinned normal is degenerate.
    /// </summary>
    public static bool Skin(InfluenceMesh mesh, int vertex, ReadOnlySpan<Matrix4x4> joints, ReadOnlySpan<Matrix4x4> normalJoints,
        out Vector3 position, out Vector3 normal)
    {
        var basePosition = mesh.Positions[vertex];
        var normals = mesh.Normals;
        var hasNormal = normals != null && !normalJoints.IsEmpty;
        var baseNormal = hasNormal ? normals![vertex] : Vector3.Zero;

        var stride = mesh.InfluenceCount;
        var sum = Vector3.Zero;
        var normalSum = Vector3.Zero;
        var total = 0f;
        for (var i = vertex * stride; i < (vertex + 1) * stride; ++i)
        {
            float weight = mesh.Weights[i];
            if (weight == 0)
                continue;

            var bone = mesh.Bones[i];
            var joint = bone >= 0 && bone < joints.Length ? joints[bone] : Matrix4x4.Identity;
            sum += weight * Vector3.Transform(basePosition, joint);
            if (hasNormal)
            {
                var normalJoint = bone >= 0 && bone < normalJoints.Length ? normalJoints[bone] : Matrix4x4.Identity;
                normalSum += weight * Vector3.TransformNormal(baseNormal, normalJoint);
            }

            total += weight;
        }

        if (total <= 0)
        {
            position = default;
            normal = Vector3.Zero;
            return false;
        }

        position = sum / total;
        if (hasNormal)
        {
            var lenSq = normalSum.LengthSquared();
            normal = lenSq > 1e-12f && float.IsFinite(lenSq) ? normalSum / MathF.Sqrt(lenSq) : Vector3.Zero;
        }
        else
        {
            normal = Vector3.Zero;
        }

        return true;
    }
}

/// <summary> Triangles picked for the glow. <see cref="Triangles"/> holds three indices into <see cref="Vertices"/> per triangle. </summary>
/// <param name="Vertices"> Indices into the mesh's vertices. </param>
internal sealed record InfluenceSelection(int[] Vertices, int[] Triangles);
