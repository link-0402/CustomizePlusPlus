using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

public class BoneInfluenceTests
{
    private const byte Single3 = 2;
    private const byte Single4 = 3;
    private const byte UByte4 = 5;
    private const byte Half4 = 14;
    private const byte UShort4 = 17;

    private const byte UsagePosition = 0;
    private const byte UsageWeights = 1;
    private const byte UsageIndices = 2;
    private const byte UsageNormal = 3;

    private const float Tolerance = 1e-4f;

    [Fact]
    public void Decode_FourInfluencesResolvesBonesThroughTheBoneTable()
    {
        var vertices = Bytes(w =>
        {
            WriteSingle3(w, new Vector3(1, 2, 3));
            w.Write(new byte[] { 255, 0, 0, 0 });
            w.Write(new byte[] { 0, 0, 0, 0 });

            WriteSingle3(w, new Vector3(4, 5, 6));
            w.Write(new byte[] { 128, 127, 0, 0 });
            w.Write(new byte[] { 1, 7, 0, 0 });
        });
        var indices = Indices(0, 1, 0);
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(0, 12, UByte4, UsageWeights),
            new VertexElementInfo(0, 16, UByte4, UsageIndices),
        };

        var mesh = InfluenceMeshDecoder.Decode(vertices, indices, Layout(2, 0, 3, stride0: 20), elements, new ushort[] { 5, 2 }, 6,
            ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        Assert.Equal(4, mesh.InfluenceCount);
        Assert.Equal(new[] { new Vector3(1, 2, 3), new Vector3(4, 5, 6) }, mesh.Positions);
        //blend index 7 is past the end of the bone table
        Assert.Equal(new short[] { 5, 5, 5, 5, 2, -1, 5, 5 }, mesh.Bones);
        Assert.Equal(new byte[] { 255, 0, 0, 0, 128, 127, 0, 0 }, mesh.Weights);
        Assert.Equal(new ushort[] { 0, 1, 0 }, mesh.Indices);
        Assert.Equal(new[] { new InfluenceSubmesh(0, 3, 0) }, mesh.Submeshes);
    }

    [Fact]
    public void Decode_EightInfluencesReadsUShort4AsBytes()
    {
        var vertices = Bytes(w =>
        {
            WriteSingle3(w, Vector3.One);
            w.Write(new byte[] { 100, 50, 40, 30, 20, 10, 5, 0 });
            w.Write(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 });
        });
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(0, 12, UShort4, UsageWeights),
            new VertexElementInfo(0, 20, UShort4, UsageIndices),
        };
        var boneTable = new ushort[] { 10, 11, 12, 13, 14, 15, 16, 17 };

        var mesh = InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: 28), elements, boneTable, 20,
            ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        Assert.Equal(8, mesh.InfluenceCount);
        Assert.Equal(new short[] { 10, 11, 12, 13, 14, 15, 16, 17 }, mesh.Bones);
        Assert.Equal(new byte[] { 100, 50, 40, 30, 20, 10, 5, 0 }, mesh.Weights);
    }

    [Theory]
    [InlineData(Single3)]
    [InlineData(Single4)]
    [InlineData(Half4)]
    public void Decode_ReadsEachPositionType(byte positionType)
    {
        var expected = new Vector3(0.5f, -1.25f, 2f); //exact in half precision too
        var positionSize = positionType switch { Single3 => 12, Single4 => 16, _ => 8 };
        var vertices = Bytes(w =>
        {
            switch (positionType)
            {
                case Single3:
                    WriteSingle3(w, expected);
                    break;
                case Single4:
                    WriteSingle3(w, expected);
                    w.Write(1f);
                    break;
                default:
                    w.Write((Half)expected.X);
                    w.Write((Half)expected.Y);
                    w.Write((Half)expected.Z);
                    w.Write((Half)1f);
                    break;
            }

            w.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 });
        });
        var elements = new[]
        {
            new VertexElementInfo(0, 0, positionType, UsagePosition),
            new VertexElementInfo(0, (byte)positionSize, UByte4, UsageWeights),
            new VertexElementInfo(0, (byte)(positionSize + 4), UByte4, UsageIndices),
        };

        var mesh = InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: (byte)(positionSize + 8)), elements,
            new ushort[] { 0 }, 1, ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        Assert.Equal(expected, mesh.Positions[0]);
    }

    [Fact]
    public void Decode_ReadsSeveralStreamsAndMakesSubmeshesMeshRelative()
    {
        //stream 0 holds two positions, stream 1 the bone data after it
        var vertices = Bytes(w =>
        {
            WriteSingle3(w, new Vector3(1, 0, 0));
            WriteSingle3(w, new Vector3(0, 1, 0));
            w.Write(new byte[] { 255, 0, 0, 0, 1, 0, 0, 0 });
            w.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 });
        });
        //the first three indices belong to another mesh
        var indices = Indices(9, 9, 9, 0, 1, 0, 1, 0, 1);
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(1, 0, UByte4, UsageWeights),
            new VertexElementInfo(1, 4, UByte4, UsageIndices),
        };
        var layout = new MeshLayout(2, 3, 6, 0, 24, 0, 12, 8, 0);
        var submeshes = new[] { new SubmeshInfo(3, 3, 0), new SubmeshInfo(6, 3, 0b10) };

        var mesh = InfluenceMeshDecoder.Decode(vertices, indices, layout, elements, new ushort[] { 3, 4 }, 5, submeshes);

        Assert.NotNull(mesh);
        Assert.Equal(new Vector3(0, 1, 0), mesh.Positions[1]);
        Assert.Equal(4, mesh.Bones[0]);
        Assert.Equal(3, mesh.Bones[4]);
        Assert.Equal(new ushort[] { 0, 1, 0, 1, 0, 1 }, mesh.Indices);
        Assert.Equal(new[] { new InfluenceSubmesh(0, 3, 0), new InfluenceSubmesh(3, 3, 0b10) }, mesh.Submeshes);
    }

    [Fact]
    public void Decode_BoneTableEntryPastTheModelBonesBecomesMinusOne()
    {
        var vertices = Bytes(w =>
        {
            WriteSingle3(w, Vector3.Zero);
            w.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 });
        });
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(0, 12, UByte4, UsageWeights),
            new VertexElementInfo(0, 16, UByte4, UsageIndices),
        };

        var mesh = InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: 20), elements, new ushort[] { 9 }, 3,
            ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        Assert.All(mesh.Bones, b => Assert.Equal(-1, b));
    }

    [Fact]
    public void Decode_UnskinnedMeshIsSkippedAndShortBuffersThrow()
    {
        var vertices = Bytes(w => WriteSingle3(w, Vector3.Zero));
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(0, 12, UByte4, UsageWeights),
            new VertexElementInfo(0, 16, UByte4, UsageIndices),
        };

        Assert.Null(InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: 20), elements, ReadOnlySpan<ushort>.Empty, 1,
            ReadOnlySpan<SubmeshInfo>.Empty));
        Assert.Throws<InvalidDataException>(() => InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: 20), elements,
            new ushort[] { 0 }, 1, ReadOnlySpan<SubmeshInfo>.Empty));
    }

    [Fact]
    public void TargetBones_IsTheBoneAloneWithoutMirroringOrPropagation()
    {
        var targets = Targets("j_ude_a_l", "j_ude_a_r", mirror: true, live: false);

        Assert.Equal(new[] { "j_ude_a_l" }, targets);
    }

    [Fact]
    public void TargetBones_AddsTheTwinWithMirrorModeAndLiveBones()
    {
        Assert.Equal(new[] { "j_ude_a_l", "j_ude_a_r" }, Targets("j_ude_a_l", "j_ude_a_r", mirror: true, live: true));
        Assert.Equal(new[] { "j_ude_a_l" }, Targets("j_ude_a_l", null, mirror: true, live: true));
        Assert.Equal(new[] { "j_ude_a_l" }, Targets("j_ude_a_l", "j_ude_a_r", mirror: false, live: true));
    }

    [Fact]
    public void TargetBones_AddsAllDescendantsOfPropagatingBones()
    {
        var targets = Targets("j_kubi", null, mirror: false, live: true, propagating: ["j_kubi"]);

        //j_kao's children come from another partial skeleton, merged by name
        Assert.Equal(new[] { "j_f_eye_l", "j_kami_a", "j_kao", "j_kubi" }, targets);
    }

    [Fact]
    public void TargetBones_PropagationOnTheTwinOnlyBringsTheTwinsChildren()
    {
        var targets = Targets("j_ude_a_l", "j_ude_a_r", mirror: true, live: true, propagating: ["j_ude_a_r"]);

        Assert.Equal(new[] { "j_te_r", "j_ude_a_l", "j_ude_a_r", "j_ude_b_r" }, targets);
    }

    [Fact]
    public void TargetBones_MainRootGivesNothing()
    {
        var targets = BoneInfluenceMath.TargetBones("n_root", null, true, true, true, _ => true, Children);

        Assert.Empty(targets);
    }

    [Fact]
    public void GlowWeights_IsTheTargetShareOfTheWeights()
    {
        var mesh = Mesh(
            [Vector3.Zero, Vector3.Zero, Vector3.Zero],
            [0, 1, 0, 0, 1, -1, 0, 0, 0, 0, 0, 0],
            [128, 127, 0, 0, 200, 55, 0, 0, 0, 0, 0, 0]);

        var glow = BoneInfluenceMath.GlowWeights(mesh, [1f, 0f]);

        Assert.Equal(128f / 255f, glow[0], Tolerance);
        Assert.Equal(0f, glow[1], Tolerance);
        Assert.Equal(0f, glow[2]);

        glow = BoneInfluenceMath.GlowWeights(mesh, [0f, 1f]);
        Assert.Equal(127f / 255f, glow[0], Tolerance);
        Assert.Equal(200f / 255f, glow[1], Tolerance);
    }

    [Fact]
    public void GlowWeights_CountsEachBoneByItsFactorAndClampsToOne()
    {
        var mesh = Mesh(
            [Vector3.Zero, Vector3.Zero],
            [0, 1, 0, 0, 0, 1, 0, 0],
            [128, 127, 0, 0, 200, 55, 0, 0]);

        //factor 1 is exactly the old target share
        Assert.Equal((float)128 / 255, BoneInfluenceMath.GlowWeights(mesh, [1f, 0f])[0]);

        var glow = BoneInfluenceMath.GlowWeights(mesh, [0.5f, 0.25f]);
        Assert.Equal((0.5f * 128 + 0.25f * 127) / 255f, glow[0], Tolerance);
        Assert.Equal((0.5f * 200 + 0.25f * 55) / 255f, glow[1], Tolerance);

        //a bone missing from a short factor list counts 0, the sum never glows past 1
        Assert.Equal(128f / 255f, BoneInfluenceMath.GlowWeights(mesh, [1f])[0], Tolerance);
        Assert.Equal(1f, BoneInfluenceMath.GlowWeights(mesh, [1f, 1f])[0], Tolerance);
    }

    [Fact]
    public void SelectTriangles_KeepsGlowingTrianglesOfVisibleSubmeshes()
    {
        var mesh = new InfluenceMesh
        {
            Positions = new Vector3[6],
            InfluenceCount = 4,
            Bones = new short[24],
            Weights = new byte[24],
            Indices = [0, 1, 2, 3, 4, 5, 2, 1, 0],
            Submeshes = [new InfluenceSubmesh(0, 6, 0), new InfluenceSubmesh(6, 3, 1)],
        };
        //vertex 2 glows, the triangle 3-4-5 is under the threshold
        float[] glow = [0, 0, 0.5f, 0.01f, 0.01f, 0.01f];

        var all = BoneInfluenceMath.SelectTriangles(mesh, glow, ReadOnlySpan<bool>.Empty);
        Assert.Equal(new[] { 0, 1, 2 }, all.Vertices);
        Assert.Equal(new[] { 0, 1, 2, 2, 1, 0 }, all.Triangles);

        var firstOnly = BoneInfluenceMath.SelectTriangles(mesh, glow, [true, false]);
        Assert.Equal(new[] { 0, 1, 2 }, firstOnly.Triangles);

        var secondOnly = BoneInfluenceMath.SelectTriangles(mesh, glow, [false, true]);
        Assert.Equal(new[] { 2, 1, 0 }, secondOnly.Vertices);
        Assert.Equal(new[] { 0, 1, 2 }, secondOnly.Triangles);
    }

    [Fact]
    public void Skin_BindPoseLeavesTheMeshInPlace()
    {
        var bind = BoneInfluenceMath.TransformMatrix(new Vector3(0.1f, 1.2f, -0.3f),
            Quaternion.CreateFromYawPitchRoll(0.4f, -0.2f, 1.1f), new Vector3(1, 1.1f, 0.9f));
        Assert.True(Matrix4x4.Invert(bind, out var inverseBind));
        var mesh = Mesh([new Vector3(0.3f, 1.5f, 0.2f)], [0, 0, 0, 0], [255, 0, 0, 0]);

        Assert.True(BoneInfluenceMath.Skin(mesh, 0, [BoneInfluenceMath.Joint(Matrix4x4.Identity, inverseBind, bind)], out var result));

        AssertClose(mesh.Positions[0], result);
    }

    [Fact]
    public void Skin_BlendsTwoBonesByWeight()
    {
        var mesh = Mesh([new Vector3(1, 1, 1)], [0, 1, 0, 0], [128, 127, 0, 0]);
        Matrix4x4[] joints = [Matrix4x4.CreateTranslation(1, 0, 0), Matrix4x4.CreateTranslation(0, 2, 0)];

        Assert.True(BoneInfluenceMath.Skin(mesh, 0, joints, out var result));

        AssertClose(new Vector3(1 + 128f / 255f, 1 + 2 * 127f / 255f, 1), result);
    }

    [Fact]
    public void Skin_MissingBoneIsIdentityAndNoWeightsIsSkipped()
    {
        var mesh = Mesh([new Vector3(1, 2, 3), new Vector3(4, 5, 6)], [-1, 0, 0, 0, 0, 0, 0, 0], [255, 0, 0, 0, 0, 0, 0, 0]);

        Assert.True(BoneInfluenceMath.Skin(mesh, 0, [Matrix4x4.CreateTranslation(9, 9, 9)], out var result));
        AssertClose(new Vector3(1, 2, 3), result);

        Assert.False(BoneInfluenceMath.Skin(mesh, 1, [Matrix4x4.Identity], out _));
    }

    [Fact]
    public void Joint_AppliesTheDeformerBeforeTheInverseBind()
    {
        var bind = Matrix4x4.CreateTranslation(0, 1, 0);
        Assert.True(Matrix4x4.Invert(bind, out var inverseBind));
        var deformer = Matrix4x4.CreateScale(2);

        var joint = BoneInfluenceMath.Joint(deformer, inverseBind, bind);

        //deformed first: (2,2,2), then the bind round trip leaves it; the other order would give (2,1,2)
        AssertClose(new Vector3(2, 2, 2), Vector3.Transform(Vector3.One, joint));
    }

    [Fact]
    public void ModelSpace_ChainsLocalTransformsThroughParents()
    {
        Matrix4x4[] local =
        [
            Matrix4x4.CreateTranslation(0, 1, 0),
            Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 1, 0),
            Matrix4x4.CreateTranslation(1, 0, 0),
        ];

        var model = BoneInfluenceMath.ModelSpace(local, [-1, 0, 1]);

        AssertClose(new Vector3(0, 2, 0), model[1].Translation);
        //the child's x offset is turned by its parent's rotation
        AssertClose(new Vector3(0, 3, 0), model[2].Translation);
    }

    [Fact]
    public void DepthLinearisation_ReversedInfiniteIsNearOverDepth()
    {
        var projection = new Matrix4x4 { M11 = 1, M22 = 1, M33 = 0, M34 = -1, M43 = 0.1f };

        Assert.True(BoneInfluenceMath.DepthLinearisation(projection, out var a, out var b));

        Assert.Equal(2f, a / (0.05f - b), Tolerance);
    }

    [Fact]
    public void DepthLinearisation_FiniteProjectionRoundTripsADistance()
    {
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(1.2f, 16f / 9f, 0.25f, 300f);
        var clip = Vector4.Transform(new Vector4(0.3f, -0.2f, -7.5f, 1), projection);

        Assert.True(BoneInfluenceMath.DepthLinearisation(projection, out var a, out var b));

        Assert.Equal(7.5f, a / (clip.Z / clip.W - b), 1e-3f);
    }

    [Fact]
    public void DepthLinearisation_OrthographicIsUnusable()
        => Assert.False(BoneInfluenceMath.DepthLinearisation(Matrix4x4.CreateOrthographic(2, 2, 0.1f, 100), out _, out _));

    [Theory]
    [InlineData(0b0000u, 0b0000u, true)]
    [InlineData(0b0000u, 0b1010u, true)]
    [InlineData(0b0010u, 0b1010u, true)]
    [InlineData(0b1010u, 0b1010u, true)]
    [InlineData(0b0100u, 0b1010u, false)]
    [InlineData(0b0110u, 0b1010u, false)]
    [InlineData(0b0001u, 0b0000u, false)]
    public void IsSubmeshVisible_NeedsEveryAttributeOfTheSubmesh(uint submeshMask, uint enabledMask, bool visible)
        => Assert.Equal(visible, BoneInfluenceMath.IsSubmeshVisible(submeshMask, enabledMask));

    [Fact]
    public void ComposeDeformerChain_AppliesTheOldestRaceFirst()
    {
        //oldest first: the entry of the race right after the model's, then the skeleton race's own entry
        var older = new Dictionary<string, Matrix4x4>
        {
            ["j_kosi"] = Matrix4x4.CreateScale(2),
            ["j_sebo_a"] = Matrix4x4.CreateScale(3),
        };
        var newer = new Dictionary<string, Matrix4x4>
        {
            ["j_kosi"] = Matrix4x4.CreateTranslation(0, 1, 0),
            ["j_kubi"] = Matrix4x4.CreateTranslation(1, 0, 0),
        };

        var chain = BoneInfluenceMath.ComposeDeformerChain([older, newer]);

        //scaled then moved: (2,3,2); the other order would give (2,4,2)
        AssertClose(new Vector3(2, 3, 2), Vector3.Transform(Vector3.One, chain["j_kosi"]));
        //a bone one entry does not list is identity for that step
        AssertClose(new Vector3(3, 3, 3), Vector3.Transform(Vector3.One, chain["j_sebo_a"]));
        AssertClose(new Vector3(2, 1, 1), Vector3.Transform(Vector3.One, chain["j_kubi"]));
        Assert.Equal(3, chain.Count);
        Assert.Empty(BoneInfluenceMath.ComposeDeformerChain([]));
    }

    [Theory]
    [InlineData("chara/equipment/e0100/model/c0101e0100_top.mdl", (ushort)101)]
    [InlineData("chara/human/c1801/obj/body/b0001/model/c1801b0001_top.mdl", (ushort)1801)]
    [InlineData(@"G:\mods\Some Mod\c0201e6015_dwn.mdl", (ushort)201)]
    [InlineData("chara/equipment/e0100/model/e0100_top.mdl", (ushort)0)]
    [InlineData("chara/weapon/w0101/obj/body/b0001/model/w0101b0001.mdl", (ushort)0)]
    [InlineData("c01.mdl", (ushort)0)]
    [InlineData("", (ushort)0)]
    public void RaceFromGamePath_ReadsTheFileNamesRaceCode(string path, ushort race)
        => Assert.Equal(race, BoneInfluenceFiles.RaceFromGamePath(path));

    [Theory]
    [InlineData("|abc_1|chara/equipment/e0100/model/c0101e0100_top.mdl", "chara/equipment/e0100/model/c0101e0100_top.mdl")]
    [InlineData(@"|x|G:\mods\a.mdl", @"G:\mods\a.mdl")]
    [InlineData("chara/equipment/e0100/model/c0101e0100_top.mdl", "chara/equipment/e0100/model/c0101e0100_top.mdl")]
    [InlineData("|unterminated", "|unterminated")]
    [InlineData("", "")]
    public void StripPenumbraPrefix_RemovesOnlyALeadingPrefix(string path, string expected)
        => Assert.Equal(expected, BoneInfluenceFiles.StripPenumbraPrefix(path));

    [Fact]
    public void ReplaceOldDefaultColor_SwapsOnlyEarlierDefaults()
    {
        //as they come back from the saved json
        Assert.Equal(BoneInfluenceMath.DefaultColor, BoneInfluenceMath.ReplaceOldDefaultColor(new Vector4(1.0f, 0.82f, 0.45f, 0.35f)));
        Assert.Equal(BoneInfluenceMath.DefaultColor, BoneInfluenceMath.ReplaceOldDefaultColor(new Vector4(0.45f, 0.8f, 1.0f, 0.35f)));

        var picked = new Vector4(1.0f, 0.82f, 0.45f, 0.5f);
        Assert.Equal(picked, BoneInfluenceMath.ReplaceOldDefaultColor(picked));
        Assert.Equal(BoneInfluenceMath.DefaultColor, BoneInfluenceMath.ReplaceOldDefaultColor(BoneInfluenceMath.DefaultColor));
    }

    [Fact]
    public void PulseColor_PeaksAtTheFullColourAndDipsToPulseLow()
    {
        var color = new Vector4(0.4f, 0.6f, 1f, 0.8f);

        var peak = BoneInfluenceMath.PulseColor(color, 0);
        Assert.Equal(0.8f, peak.W, 1e-5f);
        Assert.Equal(0.4f + 0.6f * BoneInfluenceMath.PulseWhiten, peak.X, 1e-5f);
        Assert.Equal(1f, peak.Z, 1e-5f);

        var low = BoneInfluenceMath.PulseColor(color, BoneInfluenceMath.PulsePeriod / 2);
        Assert.Equal(0.8f * BoneInfluenceMath.PulseLow, low.W, 1e-5f);
        Assert.Equal(0.4f, low.X, 1e-5f);

        Assert.Equal(peak, BoneInfluenceMath.PulseColor(color, BoneInfluenceMath.PulsePeriod * 3), new Vector4Comparer(1e-4f));
        var middle = BoneInfluenceMath.PulseColor(color, BoneInfluenceMath.PulsePeriod / 4);
        Assert.InRange(middle.W, low.W, peak.W);
    }

    [Theory]
    [InlineData(Single3)]
    [InlineData(Single4)]
    [InlineData(Half4)]
    public void Decode_ReadsVertexNormalsWhenPresent(byte normalType)
    {
        var rawNormal = new Vector3(0, 1.5f, 2f);
        var expected = Vector3.Normalize(rawNormal);
        var normalSize = normalType switch { Single3 => 12, Single4 => 16, _ => 8 };
        var vertices = Bytes(w =>
        {
            WriteSingle3(w, new Vector3(0.25f, 0.5f, 0.75f));
            switch (normalType)
            {
                case Single3:
                    WriteSingle3(w, rawNormal);
                    break;
                case Single4:
                    WriteSingle3(w, rawNormal);
                    w.Write(1f);
                    break;
                default:
                    w.Write((Half)rawNormal.X);
                    w.Write((Half)rawNormal.Y);
                    w.Write((Half)rawNormal.Z);
                    w.Write((Half)1f);
                    break;
            }

            w.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 });
        });
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(0, 12, normalType, UsageNormal),
            new VertexElementInfo(0, (byte)(12 + normalSize), UByte4, UsageWeights),
            new VertexElementInfo(0, (byte)(12 + normalSize + 4), UByte4, UsageIndices),
        };

        var mesh = InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: (byte)(12 + normalSize + 8)), elements,
            new ushort[] { 0 }, 1, ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        Assert.NotNull(mesh.Normals);
        AssertClose(expected, mesh.Normals[0]);
    }

    [Fact]
    public void Decode_LeavesNormalsNullWhenAbsent()
    {
        var vertices = Bytes(w =>
        {
            WriteSingle3(w, Vector3.One);
            w.Write(new byte[] { 255, 0, 0, 0, 0, 0, 0, 0 });
        });
        var elements = new[]
        {
            new VertexElementInfo(0, 0, Single3, UsagePosition),
            new VertexElementInfo(0, 12, UByte4, UsageWeights),
            new VertexElementInfo(0, 16, UByte4, UsageIndices),
        };

        var mesh = InfluenceMeshDecoder.Decode(vertices, Indices(0, 0, 0), Layout(1, 0, 3, stride0: 20), elements,
            new ushort[] { 0 }, 1, ReadOnlySpan<SubmeshInfo>.Empty);

        Assert.NotNull(mesh);
        Assert.Null(mesh.Normals);
    }

    [Fact]
    public void NormalJoint_UsesInverseTransposeForNonUniformScale()
    {
        var scale = Matrix4x4.CreateScale(2f, 1f, 1f);
        var normalJoint = BoneInfluenceMath.NormalJoint(scale);

        var tangent = Vector3.Transform(new Vector3(1, -1, 0), scale);
        var normal = Vector3.Normalize(Vector3.TransformNormal(Vector3.Normalize(new Vector3(1, 1, 0)), normalJoint));

        Assert.Equal(0f, Vector3.Dot(tangent, normal), Tolerance);
    }

    [Fact]
    public void Skin_RotatesNormalsWithBoneRotation()
    {
        var mesh = new InfluenceMesh
        {
            Positions = [new Vector3(0, 0, 1)],
            Normals = [Vector3.UnitZ],
            InfluenceCount = 4,
            Bones = [0, 0, 0, 0],
            Weights = [255, 0, 0, 0],
            Indices = [],
            Submeshes = [],
        };
        var rotation = Matrix4x4.CreateRotationY(MathF.PI / 2f);
        var normalJoint = BoneInfluenceMath.NormalJoint(rotation);

        Assert.True(BoneInfluenceMath.Skin(mesh, 0, [rotation], [normalJoint], out var position, out var normal));

        AssertClose(Vector3.UnitX, position);
        AssertClose(Vector3.UnitX, normal);
    }

    [Theory]
    [InlineData("chara/human/c0801/obj/body/b0002/model/c0801b0002_top.mdl", true)]
    [InlineData("chara/human/c0201/obj/body/b0002/model/c0201b0002_top.mdl", true)]
    [InlineData("chara/human/c0801/obj/body/b0003/model/c0801b0003_top.mdl", true)]
    [InlineData("chara/human/c0801/obj/face/f0002/model/c0801f0002_fac.mdl", false)]
    [InlineData("chara/equipment/e0000/model/c0201e0000_top.mdl", false)]
    [InlineData("chara/human/c0801/obj/hair/h0181/model/c0801h0181_hir.mdl", false)]
    public void ShouldSkipModelForGlow_SkipsOnlyInternalBodyHelperModels(string path, bool expected)
        => Assert.Equal(expected, BoneInfluenceFiles.ShouldSkipModelForGlow(path));

    [Fact]
    public void IsFaceModel_DetectsFaceByPathOrMaterialShader()
    {
        Assert.True(BoneInfluenceFiles.IsFaceModel("chara/human/c0801/obj/face/f0002/model/c0801f0002_fac.mdl", null));
        Assert.True(BoneInfluenceFiles.IsFaceModel("G:/mods/custom_face.mdl",
            [new BoneInfluenceFiles.MaterialInfo("characterocclusion.shpk", 0)]));
        Assert.True(BoneInfluenceFiles.IsFaceModel("G:/mods/custom_face.mdl",
            [new BoneInfluenceFiles.MaterialInfo("iris.shpk", 0)]));
        Assert.False(BoneInfluenceFiles.IsFaceModel("chara/human/c0801/obj/hair/h0181/model/c0801h0181_hir.mdl",
            [new BoneInfluenceFiles.MaterialInfo("hair.shpk", 0)]));
    }

    [Theory]
    [InlineData("characterocclusion.shpk", 0u, null, true, true)]
    [InlineData("charactertattoo.shpk", 0u, null, true, true)]
    [InlineData("characterglass.shpk", 0u, null, false, true)]
    [InlineData("charactertransparency.shpk", 0u, null, false, true)]
    [InlineData("character.shpk", 0x10u, null, false, true)]
    [InlineData("hair.shpk", 0u, null, true, true)]
    [InlineData("hair.shpk", 0u, null, false, false)]
    [InlineData("skin.shpk", 0u, null, true, false)]
    [InlineData("iris.shpk", 0u, null, true, false)]
    [InlineData("character.shpk", 0u, null, false, false)]
    [InlineData(null, 0u, "/mt_c0801f0002_etc_c.mtrl", true, true)]
    [InlineData(null, 0u, "/mt_c0801f0002_etc_b.mtrl", true, true)]
    [InlineData(null, 0u, "/mt_c0801f0002_fac_a.mtrl", true, false)]
    public void ShouldExcludeMeshFromGlow_FiltersOverlaysTransparentsAndFaceCards(string? shader, uint flags, string? mdlName,
        bool isFaceModel, bool expected)
    {
        BoneInfluenceFiles.MaterialInfo? material = shader != null ? new BoneInfluenceFiles.MaterialInfo(shader, flags) : null;
        Assert.Equal(expected, BoneInfluenceFiles.ShouldExcludeMeshFromGlow(material, mdlName, isFaceModel));
    }

    private sealed class Vector4Comparer(float tolerance) : IEqualityComparer<Vector4>
    {
        public bool Equals(Vector4 a, Vector4 b)
            => Vector4.Distance(a, b) <= tolerance;

        public int GetHashCode(Vector4 value)
            => 0;
    }

    private static readonly Dictionary<string, string[]> Hierarchy = new()
    {
        ["n_root"] = ["j_kosi"],
        ["j_kosi"] = ["j_kubi"],
        ["j_kubi"] = ["j_kao"],
        ["j_kao"] = ["j_f_eye_l", "j_kami_a"],
        ["j_ude_a_l"] = ["j_ude_b_l"],
        ["j_ude_b_l"] = ["j_te_l"],
        ["j_ude_a_r"] = ["j_ude_b_r"],
        ["j_ude_b_r"] = ["j_te_r"],
    };

    private static IEnumerable<string> Children(string name)
        => Hierarchy.TryGetValue(name, out var children) ? children : [];

    private static string[] Targets(string bone, string? twin, bool mirror, bool live, string[]? propagating = null)
        => BoneInfluenceMath.TargetBones(bone, twin, mirror, live, false, n => propagating?.Contains(n) == true, Children)
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static InfluenceMesh Mesh(Vector3[] positions, short[] bones, byte[] weights)
        => new()
        {
            Positions = positions,
            InfluenceCount = 4,
            Bones = bones,
            Weights = weights,
            Indices = [],
            Submeshes = [],
        };

    private static MeshLayout Layout(int vertexCount, int startIndex, int indexCount, byte stride0)
        => new(vertexCount, startIndex, indexCount, 0, 0, 0, stride0, 0, 0);

    private static byte[] Indices(params ushort[] indices)
        => Bytes(w =>
        {
            foreach (var index in indices)
                w.Write(index);
        });

    private static byte[] Bytes(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
            write(writer);

        return stream.ToArray();
    }

    private static void WriteSingle3(BinaryWriter writer, Vector3 value)
    {
        writer.Write(value.X);
        writer.Write(value.Y);
        writer.Write(value.Z);
    }

    private static void AssertClose(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"Expected {expected}, got {actual}");
}
