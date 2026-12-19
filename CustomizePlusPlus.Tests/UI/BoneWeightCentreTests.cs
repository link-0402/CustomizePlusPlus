using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

public class BoneWeightCentreTests
{
    private const float Tolerance = 1e-4f;

    [Fact]
    public void SubmeshSums_PairsTheBonesOfEachVertex()
    {
        //vertex 1 is split 128/127 between the bones
        var mesh = Mesh(
            [new Vector3(1, 0, 0), new Vector3(0, 2, 0)],
            [0, 0, 0, 0, 0, 1, 0, 0],
            [255, 0, 0, 0, 128, 127, 0, 0],
            [0, 1, 0],
            [new InfluenceSubmesh(0, 3, 0)]);
        const float a0 = 128f / 255f, a1 = 127f / 255f;

        var pairs = Assert.Single(BoneWeightCentreMath.SubmeshSums(mesh));

        Assert.Equal(new (short, short)[] { (0, 0), (0, 1), (1, 0), (1, 1) }, pairs.Select(p => (p.Bone, p.Partner)));
        Assert.Equal(1 + a0 * a0, pairs[0].Weight, Tolerance);
        AssertClose(new Vector3(1, 2 * a0 * a0, 0), pairs[0].WeightedPosition);
        Assert.Equal(a0 * a1, pairs[1].Weight, Tolerance);
        AssertClose(new Vector3(0, 2 * a0 * a1, 0), pairs[1].WeightedPosition);
        Assert.Equal(a0 * a1, pairs[2].Weight, Tolerance);
        Assert.Equal(a1 * a1, pairs[3].Weight, Tolerance);
        //over its partners a bone's weight is its plain vertex weight
        Assert.Equal(1 + a0, pairs[0].Weight + pairs[1].Weight, Tolerance);
    }

    [Fact]
    public void SubmeshSums_EightInfluencesAndBonesPastTheCountHaveNoBone()
    {
        //bone 2 is past the bone count and joins the unweighted bone -1 as partner -1
        short[] bones = [0, 1, 2, -1, 0, 0, 0, 0];
        byte[] weights = [100, 80, 40, 35, 0, 0, 0, 0];
        var position = new Vector3(1, 2, 3);
        const float a0 = 100f / 255f, a1 = 80f / 255f, none = 75f / 255f;

        var pairs = Assert.Single(BoneWeightCentreMath.SubmeshSums([position], 8, bones, weights, [0, 0, 0], [new InfluenceSubmesh(0, 3, 0)],
            2));

        Assert.Equal(new (short, short)[] { (0, -1), (0, 0), (0, 1), (1, -1), (1, 0), (1, 1) }, pairs.Select(p => (p.Bone, p.Partner)));
        Assert.Equal(a0 * none, pairs[0].Weight, Tolerance);
        AssertClose(position * (a0 * none), pairs[0].WeightedPosition);
        Assert.Equal(a0, pairs[0].Weight + pairs[1].Weight + pairs[2].Weight, Tolerance);
        Assert.Equal(a1, pairs[3].Weight + pairs[4].Weight + pairs[5].Weight, Tolerance);
    }

    [Fact]
    public void Decode_WorksOutThePairSums()
    {
        //the same mesh as the decoder's bone table test: blend index 7 is past the end of the table and has no bone
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(1f);
            writer.Write(2f);
            writer.Write(3f);
            writer.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 });
            writer.Write(4f);
            writer.Write(5f);
            writer.Write(6f);
            writer.Write(new byte[] { 128, 127, 0, 0, 1, 7, 0, 0 });
        }

        byte[] indices = [0, 0, 1, 0, 0, 0];
        VertexElementInfo[] elements = [new(0, 0, 2, 0), new(0, 12, 5, 1), new(0, 16, 5, 2)];

        var mesh = InfluenceMeshDecoder.Decode(stream.ToArray(), indices, new MeshLayout(2, 0, 3, 0, 0, 0, 20, 0, 0), elements,
            new ushort[] { 5, 2 }, 6, ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        var pairs = Assert.Single(mesh.SubmeshBonePairs);
        Assert.Equal(new (short, short)[] { (2, -1), (2, 2), (5, 5) }, pairs.Select(p => (p.Bone, p.Partner)));
        Assert.Equal(128f / 255f * 127f / 255f, pairs[0].Weight, Tolerance);
        Assert.Equal(128f / 255f * 128f / 255f, pairs[1].Weight, Tolerance);
        AssertClose(new Vector3(4, 5, 6) * (128f / 255f * 128f / 255f), pairs[1].WeightedPosition);
        Assert.Equal(1f, pairs[2].Weight, Tolerance);
        AssertClose(new Vector3(1, 2, 3), pairs[2].WeightedPosition);
    }

    /// <summary> Three joints for <see cref="SkinnedMesh"/>'s bones with rotations, translations, non-uniform scales and a deformer. </summary>
    private static Matrix4x4[] SkinnedJoints()
    {
        Matrix4x4 Joint(Vector3 bindTranslation, float bindYaw, Vector3 poseTranslation, Quaternion poseRotation, Vector3 poseScale,
            Matrix4x4 deformer)
        {
            var bind = BoneInfluenceMath.TransformMatrix(bindTranslation, Quaternion.CreateFromYawPitchRoll(bindYaw, 0, 0), Vector3.One);
            Assert.True(Matrix4x4.Invert(bind, out var inverseBind));
            var pose = BoneInfluenceMath.TransformMatrix(poseTranslation, poseRotation, poseScale);
            return BoneInfluenceMath.Joint(deformer, inverseBind, pose);
        }

        return
        [
            Joint(new Vector3(0, 1, 0), 0.2f, new Vector3(0.1f, 1.1f, 0), Quaternion.CreateFromYawPitchRoll(0.3f, 0.1f, -0.2f),
                new Vector3(1.5f, 0.8f, 1.2f), Matrix4x4.Identity),
            Joint(new Vector3(0.2f, 1.3f, 0), -0.4f, new Vector3(0.3f, 1.2f, 0.2f), Quaternion.CreateFromYawPitchRoll(-0.5f, 0.4f, 0.3f),
                new Vector3(2, 2, 0.5f), Matrix4x4.CreateScale(1.1f, 0.9f, 1)),
            Joint(new Vector3(-0.2f, 1.3f, 0.1f), 1.1f, new Vector3(-0.4f, 1.0f, 0.3f), Quaternion.CreateFromYawPitchRoll(1.2f, -0.3f, 0.6f),
                new Vector3(0.7f, 1.3f, 1.9f), Matrix4x4.CreateTranslation(0, 0.05f, 0)),
        ];
    }

    /// <summary> Vertices split over several bones, one with weight that has no bone, one with a duplicate bone, totals other than 255. </summary>
    private static InfluenceMesh SkinnedMesh()
        => WithSums(Mesh(
            [
                new Vector3(0.1f, 1.0f, 0.2f), new Vector3(0.3f, 1.2f, -0.1f), new Vector3(-0.2f, 0.9f, 0.4f),
                new Vector3(0.5f, 1.5f, 0.0f), new Vector3(0.0f, 1.1f, 0.3f), new Vector3(0.2f, 1.3f, -0.2f),
            ],
            [0, 1, 0, 0, 1, 2, 0, 0, 0, 1, 2, 0, 2, -1, 0, 0, 0, 0, 0, 0, 1, 2, 0, 0],
            [200, 55, 0, 0, 128, 127, 0, 0, 100, 80, 75, 0, 180, 75, 0, 0, 150, 50, 0, 0, 60, 40, 0, 0],
            [0, 1, 2, 3, 4, 5],
            [new InfluenceSubmesh(0, 6, 0)]));

    [Theory]
    [InlineData(3)]
    //bone 2 is missing from the skeleton: Skin keeps it in place, so must the centre
    [InlineData(2)]
    public void Centre_IsTheWeightedAverageOfTheSkinnedVertices(int jointCount)
    {
        var mesh = SkinnedMesh();
        var joints = SkinnedJoints()[..jointCount];

        var centres = Centres(mesh, joints);

        for (short bone = 0; bone < 3; ++bone)
        {
            var sum = Vector3.Zero;
            var total = 0f;
            for (var v = 0; v < mesh.Positions.Length; ++v)
            {
                var share = Share(mesh, v, bone);
                if (share == 0)
                    continue;

                Assert.True(BoneInfluenceMath.Skin(mesh, v, joints, out var skinned));
                sum += share * skinned;
                total += share;
            }

            Assert.True(centres.TryGetValue(bone, out var centre));
            Assert.Equal(total, centre.Weight, Tolerance);
            AssertClose(sum / total, centre.Sum / centre.Weight);
        }
    }

    [Fact]
    public void VisibleSums_KeepsAVertexAHiddenSubmeshShares()
    {
        //vertex 2 is in both submeshes, the first is hidden
        var mesh = WithSums(Mesh(
            [new Vector3(1, 0, 0), new Vector3(2, 0, 0), new Vector3(3, 0, 0), new Vector3(4, 0, 0)],
            [0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0],
            [255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0],
            [0, 1, 2, 2, 3, 2],
            [new InfluenceSubmesh(0, 3, 0b1), new InfluenceSubmesh(3, 3, 0)]));

        var hidden = BoneWeightCentreMath.VisibleSums([mesh], 0);
        var pair = Assert.Single(hidden);
        Assert.Equal(((short)1, (short)1), (pair.Bone, pair.Partner));
        Assert.Equal(2f, pair.Weight, Tolerance);
        AssertClose(new Vector3(7, 0, 0), pair.WeightedPosition);

        //both shown: vertex 2 counts once per submesh
        var shown = BoneWeightCentreMath.VisibleSums([mesh], 0b1);
        Assert.Equal(new (short, short)[] { (0, 0), (1, 1) }, shown.Select(p => (p.Bone, p.Partner)));
        Assert.Equal(3f, shown[1].Weight, Tolerance);
    }

    private static readonly Dictionary<string, string[]> Hierarchy = new()
    {
        ["j_mune_l"] = ["iv_c_mune_l", "iv_mune_side_l"],
        ["iv_c_mune_l"] = ["iv_c_mune_b_l"],
        ["j_sebo_c"] = ["j_mune_l"],
    };

    private static IEnumerable<string> Children(string name)
        => Hierarchy.TryGetValue(name, out var children) ? children : [];

    /// <summary> As with the Main filter: the body bones have dots, the IVCS bones below the breast don't. </summary>
    private static IReadOnlyList<string> DescendantsOf(string name)
        => DescendantsShowing("j_sebo_c", "j_mune_l")(name);

    private static Func<string, IReadOnlyList<string>> DescendantsShowing(params string[] shown)
        => name => BoneWeightCentreMath.Descendants(name, Children, shown.Contains);

    [Fact]
    public void TryCentreWithDescendants_AShownChildIsNotBorrowed()
    {
        //as with All: the child has its own dot, the parent must not land on it
        var sums = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>
        {
            ["j_mune_l"] = (new Vector3(1, 0, 0), 1),
            ["iv_c_mune_l"] = (new Vector3(100, 0, 0), 10),
        };
        var allShown = DescendantsShowing("j_sebo_c", "j_mune_l", "iv_c_mune_l", "iv_c_mune_b_l", "iv_mune_side_l");

        Assert.False(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", sums, new HashSet<string>(), allShown, out _));
        //the same bones with the child hidden: the parent takes the child's weight
        Assert.True(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", sums, new HashSet<string>(), DescendantsOf, out var centre));
        AssertClose(new Vector3(101f / 11, 0, 0), centre);
    }

    [Fact]
    public void TryCentreWithDescendants_TakesOtherHiddenChildrenNextToAShownOne()
    {
        var sums = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>
        {
            ["j_mune_l"] = (new Vector3(1, 0, 0), 1),
            ["iv_c_mune_l"] = (new Vector3(100, 0, 0), 10),
            ["iv_mune_side_l"] = (new Vector3(0, 40, 0), 10),
        };

        Assert.True(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", sums, new HashSet<string>(),
            DescendantsShowing("j_mune_l", "iv_c_mune_l"), out var centre));
        AssertClose(new Vector3(1f / 11, 40f / 11, 0), centre);
    }

    [Fact]
    public void TryCentreWithDescendants_AShownChildKeepsItsHiddenGrandchildren()
    {
        //the grandchild belongs to the shown child's dot, which may itself fall back onto it
        var sums = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>
        {
            ["j_mune_l"] = (new Vector3(1, 0, 0), 1),
            ["iv_c_mune_b_l"] = (new Vector3(0, 80, 0), 10),
        };
        var childShown = DescendantsShowing("j_mune_l", "iv_c_mune_l");

        Assert.Equal(new[] { "iv_mune_side_l" }, childShown("j_mune_l"));
        Assert.False(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", sums, new HashSet<string>(), childShown, out _));
        Assert.True(BoneWeightCentreMath.TryCentreWithDescendants("iv_c_mune_l", sums, new HashSet<string>(), childShown, out var centre));
        AssertClose(new Vector3(0, 8, 0), centre);
    }

    [Fact]
    public void TryCentreWithDescendants_OwnWeightAboveTheThresholdIgnoresDescendants()
    {
        var sums = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>
        {
            ["j_sebo_c"] = (new Vector3(0, 10, 0), 10),
            ["j_mune_l"] = (new Vector3(100, 0, 0), 10),
        };

        Assert.True(BoneWeightCentreMath.TryCentreWithDescendants("j_sebo_c", sums, new HashSet<string>(),
            _ => throw new InvalidOperationException("descendants asked for"), out var centre));
        AssertClose(new Vector3(0, 1, 0), centre);
    }

    [Fact]
    public void TryCentreWithDescendants_LowOwnWeightAddsChildrenAndGrandchildren()
    {
        //the breast bone has a little weight of its own, the mesh is on its child and grandchild
        var sums = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>
        {
            ["j_mune_l"] = (new Vector3(1, 0, 0), 1),
            ["iv_c_mune_l"] = (new Vector3(6, 0, 0), 3),
            ["iv_c_mune_b_l"] = (new Vector3(0, 8, 0), 4),
            ["j_sebo_c"] = (new Vector3(0, 0, 900), 9),
        };

        Assert.True(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", sums, new HashSet<string>(), DescendantsOf, out var centre));
        //(1+6, 8, 0) over 1+3+4, the parent j_sebo_c is not a descendant
        AssertClose(new Vector3(7f / 8, 1, 0), centre);
    }

    [Fact]
    public void TryCentreWithDescendants_NoWeightAnywhereOrUnposedGivesNoCentre()
    {
        var empty = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>();
        Assert.False(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", empty, new HashSet<string>(), DescendantsOf, out _));

        var little = new Dictionary<string, (Vector3 WeightedPosition, float Weight)>
        {
            ["j_mune_l"] = (Vector3.One, 1),
            ["iv_c_mune_b_l"] = (Vector3.One, 1),
        };
        Assert.False(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", little, new HashSet<string>(), DescendantsOf, out _));

        var enough = new Dictionary<string, (Vector3 WeightedPosition, float Weight)> { ["iv_c_mune_l"] = (Vector3.One, 10) };
        Assert.True(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", enough, new HashSet<string>(), DescendantsOf, out _));
        //a contributing bone that couldn't be posed this frame keeps the dot on the joint
        Assert.False(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", enough, new HashSet<string> { "iv_c_mune_b_l" }, DescendantsOf,
            out _));
        Assert.False(BoneWeightCentreMath.TryCentreWithDescendants("j_mune_l", enough, new HashSet<string> { "j_mune_l" }, DescendantsOf,
            out _));
    }

    [Fact]
    public void Descendants_StopsOnCyclesAndSelfParents()
    {
        var children = new Dictionary<string, string[]>
        {
            ["a"] = ["a", "b"],
            ["b"] = ["c", "a"],
            ["c"] = ["b", "c", "d"],
        };

        var result = BoneWeightCentreMath.Descendants("a", name => children.TryGetValue(name, out var list) ? list : []);

        Assert.Equal(new[] { "b", "c", "d" }, result);
        Assert.Empty(BoneWeightCentreMath.Descendants("x", _ => []));
    }

    [Fact]
    public void Descendants_NeitherListsNorEntersShownBones()
    {
        //d is only reachable through the shown c; the cycles still end
        var children = new Dictionary<string, string[]>
        {
            ["a"] = ["a", "b", "e"],
            ["b"] = ["c", "a"],
            ["c"] = ["b", "c", "d"],
        };

        var result = BoneWeightCentreMath.Descendants("a", name => children.TryGetValue(name, out var list) ? list : [], name => name == "c");

        Assert.Equal(new[] { "b", "e" }, result);
    }

    [Fact]
    public void BoneGroups_FindsEachBonesPairs()
    {
        BonePairSum[] pairs =
        [
            Pair(0, -1), Pair(0, 0), Pair(0, 2),
            Pair(1, 1),
            //past the bone count: left out
            Pair(5, 0), Pair(5, 5),
            //the list ends in the middle of this bone's partners
            Pair(2, 0), Pair(2, 2),
        ];
        var groups = new List<(short Bone, int Start, int Count)> { (9, 9, 9) };

        BoneWeightCentreMath.BoneGroups(pairs, 3, groups);

        Assert.Equal(new (short, int, int)[] { (0, 0, 3), (1, 3, 1), (2, 6, 2) }, groups);
    }

    [Fact]
    public void BoneGroups_EmptyAndOutOfRange()
    {
        var groups = new List<(short Bone, int Start, int Count)> { (9, 9, 9) };

        BoneWeightCentreMath.BoneGroups([], 3, groups);
        Assert.Empty(groups);

        BoneWeightCentreMath.BoneGroups([Pair(-1, 0), Pair(3, 3)], 3, groups);
        Assert.Empty(groups);

        BoneWeightCentreMath.BoneGroups([Pair(2, 0)], 3, groups);
        Assert.Equal(new (short, int, int)[] { (2, 0, 1) }, groups);
    }

    private static BonePairSum Pair(short bone, short partner)
        => new(bone, partner, Vector3.One, 1);

    [Fact]
    public void VisibleSums_SkipsMeshesWithoutSums()
    {
        var mesh = Mesh([Vector3.One], [0, 0, 0, 0], [255, 0, 0, 0], [0, 0, 0], [new InfluenceSubmesh(0, 3, 0)]);

        Assert.Empty(BoneWeightCentreMath.VisibleSums([mesh], 0));
    }

    [Fact]
    public void AddPosed_IdentityJointKeepsTheBindCentre()
    {
        var sum = Vector3.Zero;
        var weight = 0f;

        BoneWeightCentreMath.AddPosed(ref sum, ref weight, new Vector3(10, 20, 30), 5, Matrix4x4.Identity);

        Assert.True(BoneWeightCentreMath.TryCentre(sum, weight, out var centre));
        AssertClose(new Vector3(2, 4, 6), centre);
    }

    [Fact]
    public void AddPosed_MovesTheCentreWithTheJoint()
    {
        var sum = Vector3.Zero;
        var weight = 0f;
        //turns x onto y, then moves up 1
        var joint = Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0, 1);

        BoneWeightCentreMath.AddPosed(ref sum, ref weight, new Vector3(10, 0, 0), 5, joint);

        Assert.True(BoneWeightCentreMath.TryCentre(sum, weight, out var centre));
        AssertClose(new Vector3(0, 2, 1), centre);
    }

    [Fact]
    public void AddPosed_WeighsModelsByTheirWeight()
    {
        var sum = Vector3.Zero;
        var weight = 0f;

        //model A: centre (1,0,0), weight 6, moved by +1 x; model B: centre (0,0,0), weight 2, moved by +4 y
        BoneWeightCentreMath.AddPosed(ref sum, ref weight, new Vector3(6, 0, 0), 6, Matrix4x4.CreateTranslation(1, 0, 0));
        BoneWeightCentreMath.AddPosed(ref sum, ref weight, Vector3.Zero, 2, Matrix4x4.CreateTranslation(0, 4, 0));

        Assert.Equal(8f, weight, Tolerance);
        Assert.True(BoneWeightCentreMath.TryCentre(sum, weight, out var centre));
        //(2,0,0) × 6 and (0,4,0) × 2 over 8
        AssertClose(new Vector3(1.5f, 1, 0), centre);
    }

    [Fact]
    public void AddPosed_IgnoresModelsWithoutWeight()
    {
        var sum = Vector3.Zero;
        var weight = 0f;

        BoneWeightCentreMath.AddPosed(ref sum, ref weight, Vector3.One, 0, Matrix4x4.Identity);
        BoneWeightCentreMath.AddPosed(ref sum, ref weight, Vector3.One, float.NaN, Matrix4x4.Identity);

        Assert.Equal(Vector3.Zero, sum);
        Assert.Equal(0f, weight);
    }

    [Fact]
    public void TryCentre_CountsTheWeightOfEveryModel()
    {
        var each = BoneWeightCentreMath.MinimumWeight * 0.75f;
        var sum = Vector3.Zero;
        var weight = 0f;

        BoneWeightCentreMath.AddBone([new BonePairSum(0, 0, Vector3.UnitX * each, each)], [Matrix4x4.Identity], ref sum, ref weight);
        Assert.False(BoneWeightCentreMath.TryCentre(sum, weight, out _));

        BoneWeightCentreMath.AddBone([new BonePairSum(3, 3, Vector3.UnitY * each, each)], [], ref sum, ref weight);
        Assert.True(BoneWeightCentreMath.TryCentre(sum, weight, out var centre));
        AssertClose(new Vector3(0.5f, 0.5f, 0), centre);
    }

    [Fact]
    public void TryCentre_FallsBackBelowTheThresholdAndWhenNotFinite()
    {
        //no worn model has the bone
        Assert.False(BoneWeightCentreMath.TryCentre(Vector3.Zero, 0, out _));
        Assert.False(BoneWeightCentreMath.TryCentre(Vector3.One, BoneWeightCentreMath.MinimumWeight * 0.99f, out _));
        Assert.True(BoneWeightCentreMath.TryCentre(Vector3.One * BoneWeightCentreMath.MinimumWeight, BoneWeightCentreMath.MinimumWeight,
            out var centre));
        AssertClose(Vector3.One, centre);

        Assert.False(BoneWeightCentreMath.TryCentre(new Vector3(float.NaN, 0, 0), 10, out _));
        Assert.False(BoneWeightCentreMath.TryCentre(new Vector3(float.PositiveInfinity, 0, 0), 10, out _));
        Assert.False(BoneWeightCentreMath.TryCentre(Vector3.One, float.NaN, out _));
    }

    /// <summary> Per bone, the running total <see cref="BoneWeightCentreMath.AddBone"/> gives over the mesh's visible pairs. </summary>
    private static Dictionary<short, (Vector3 Sum, float Weight)> Centres(InfluenceMesh mesh, Matrix4x4[] joints)
    {
        var result = new Dictionary<short, (Vector3 Sum, float Weight)>();
        foreach (var group in BoneWeightCentreMath.VisibleSums([mesh], 0).GroupBy(p => p.Bone))
        {
            var sum = Vector3.Zero;
            var weight = 0f;
            BoneWeightCentreMath.AddBone(group.ToArray(), joints, ref sum, ref weight);
            result[group.Key] = (sum, weight);
        }

        return result;
    }

    private static float Share(InfluenceMesh mesh, int vertex, short bone)
    {
        var total = 0f;
        var share = 0f;
        for (var i = vertex * mesh.InfluenceCount; i < (vertex + 1) * mesh.InfluenceCount; ++i)
        {
            total += mesh.Weights[i];
            if (mesh.Bones[i] == bone && mesh.Weights[i] != 0)
                share += mesh.Weights[i];
        }

        return total == 0 ? 0 : share / total;
    }

    private static InfluenceMesh Mesh(Vector3[] positions, short[] bones, byte[] weights, ushort[] indices, InfluenceSubmesh[] submeshes)
        => new()
        {
            Positions = positions,
            InfluenceCount = 4,
            Bones = bones,
            Weights = weights,
            Indices = indices,
            Submeshes = submeshes,
        };

    private static InfluenceMesh WithSums(InfluenceMesh mesh)
        => new()
        {
            Positions = mesh.Positions,
            InfluenceCount = mesh.InfluenceCount,
            Bones = mesh.Bones,
            Weights = mesh.Weights,
            Indices = mesh.Indices,
            Submeshes = mesh.Submeshes,
            SubmeshBonePairs = BoneWeightCentreMath.SubmeshSums(mesh),
        };

    private static void AssertClose(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"Expected {expected}, got {actual}");
}
