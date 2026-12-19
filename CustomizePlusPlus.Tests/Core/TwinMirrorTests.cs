using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.Core;

/// <summary> Mirror Mode's twin edit worked out from the reference poses of a bone and its twin. </summary>
public class TwinMirrorTests
{
    private const float Tolerance = 1e-4f;
    private const double RotationTolerance = 1e-6; // 1 - |dot|

    private static readonly Matrix4x4 ZFlip = Matrix4x4.CreateScale(1, 1, -1);
    private static readonly Matrix4x4 YFlip = Matrix4x4.CreateScale(1, -1, 1);
    private static readonly Matrix4x4 XFlip = Matrix4x4.CreateScale(-1, 1, 1);

    //iv_nitoukin_l/r on IVCS based skeletons, as measured
    private static readonly Matrix4x4 Nitoukin = Rows(
        new Vector3(1, 0, 0),
        new Vector3(0, -MathF.Sqrt(0.5f), -MathF.Sqrt(0.5f)),
        new Vector3(0, -MathF.Sqrt(0.5f), MathF.Sqrt(0.5f)));

    //not symmetric, so a transposed mirror would show
    private static readonly Matrix4x4 Skewed = Rows(
        new Vector3(0, -1, 0),
        new Vector3(0, 0, -1),
        new Vector3(-1, 0, 0));

    public static TheoryData<string> Mirrors => new() { nameof(ZFlip), nameof(YFlip), nameof(XFlip), nameof(Nitoukin), nameof(Skewed) };

    [Fact]
    public void Reflect_ZFlipMatchesTheStandardReflection()
    {
        var edit = SampleEdit();

        AssertSameTransform(edit.GetStandardReflection(), TwinMirror.Reflect(edit, ZFlip));
    }

    [Fact]
    public void Reflect_YFlipMatchesTheSpecialReflection()
    {
        var edit = SampleEdit();

        AssertSameTransform(edit.GetSpecialReflection(), TwinMirror.Reflect(edit, YFlip));
    }

    [Theory]
    [MemberData(nameof(Mirrors))]
    public void Between_RecoversTheMirrorTheTwinWasBuiltWith(string name)
    {
        var mirror = MirrorNamed(name);
        var random = new Random(7);
        for (var i = 0; i < 200; i++)
        {
            var bonePosition = RandomVector(random, -1, 1);
            var boneRotation = RandomRotation(random);
            var twinRotation = TwinRotation(boneRotation, mirror);

            var found = TwinMirror.Between(bonePosition, boneRotation, Mirror(bonePosition), twinRotation);

            Assert.NotNull(found);
            AssertClose(mirror, found.Value);
        }
    }

    [Theory]
    [MemberData(nameof(Mirrors))]
    public void Reflect_TwinEditIsTheMirrorImageOfTheBoneEdit(string name)
    {
        var mirror = MirrorNamed(name);
        var random = new Random(11);
        for (var i = 0; i < 200; i++)
        {
            var boneRotation = RandomRotation(random);
            var twinRotation = TwinRotation(boneRotation, mirror);
            var found = TwinMirror.Between(Vector3.Zero, boneRotation, Vector3.Zero, twinRotation)!.Value;

            AssertMirroredEdits(boneRotation, twinRotation, found, i == 0 ? SampleEdit() : RandomEdit(random));
        }
    }

    [Fact]
    public void Reflect_TwinEditIsTheMirrorImageForAnyPairOfFrames()
    {
        var random = new Random(23);
        for (var i = 0; i < 500; i++)
        {
            var boneRotation = RandomRotation(random);
            var twinRotation = RandomRotation(random);
            var bonePosition = RandomVector(random, -1, 1);
            var found = TwinMirror.Between(bonePosition, boneRotation, Mirror(bonePosition), twinRotation)!.Value;

            AssertMirroredEdits(boneRotation, twinRotation, found, i == 0 ? SampleEdit() : RandomEdit(random));
        }
    }

    [Fact]
    public void Between_IsNullWhenTheTwinIsNotAtTheMirrorImage()
    {
        var bonePosition = new Vector3(0.1f, 1.2f, 0.05f);
        var rotation = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0.7f);
        var twinRotation = TwinRotation(rotation, ZFlip);

        Assert.Null(TwinMirror.Between(bonePosition, rotation, bonePosition, twinRotation));
        Assert.Null(TwinMirror.Between(bonePosition, rotation, Mirror(bonePosition) + new Vector3(0, 0.01f, 0), twinRotation));
        Assert.NotNull(TwinMirror.Between(bonePosition, rotation, Mirror(bonePosition) + new Vector3(0, 0.002f, 0), twinRotation));
    }

    [Fact]
    public void Between_IsNullForAnUnusableTransform()
    {
        var bonePosition = new Vector3(0.1f, 1.2f, 0.05f);
        var rotation = Quaternion.CreateFromYawPitchRoll(0.3f, -0.2f, 0.7f);

        Assert.Null(TwinMirror.Between(bonePosition, default, Mirror(bonePosition), rotation));
        Assert.Null(TwinMirror.Between(bonePosition, rotation, Mirror(bonePosition), default));
        Assert.Null(TwinMirror.Between(new Vector3(float.NaN), rotation, Mirror(bonePosition), rotation));
    }

    /// <summary>
    /// Applies the edit to the bone and the reflected edit to the twin, as the game does (model rotation times the edit, the
    /// translation turned by the model rotation), and checks the twin's change is the bone's change mirrored in model X.
    /// </summary>
    private static void AssertMirroredEdits(Quaternion boneRotation, Quaternion twinRotation, Matrix4x4 mirror, BoneTransform edit)
    {
        var reflected = TwinMirror.Reflect(edit, mirror);

        var boneTurn = boneRotation * GizmoMath.FromEulerDegrees(edit.Rotation) * Quaternion.Inverse(boneRotation);
        var twinTurn = twinRotation * GizmoMath.FromEulerDegrees(reflected.Rotation) * Quaternion.Inverse(twinRotation);
        AssertSameRotation(new Quaternion(boneTurn.X, -boneTurn.Y, -boneTurn.Z, boneTurn.W), twinTurn);

        AssertClose(Mirror(Vector3.Transform(edit.Translation, boneRotation)), Vector3.Transform(reflected.Translation, twinRotation));

        //the game turns the translation by the already edited rotation, which must mirror as well
        var editedBone = boneRotation * GizmoMath.FromEulerDegrees(edit.Rotation);
        var editedTwin = twinRotation * GizmoMath.FromEulerDegrees(reflected.Rotation);
        AssertClose(Mirror(Vector3.Transform(edit.Translation, editedBone)), Vector3.Transform(reflected.Translation, editedTwin));

        Assert.Equal(edit.Scaling, reflected.Scaling);
    }

    /// <summary> The twin frame for which <see cref="TwinMirror.Between"/> gives <paramref name="mirror"/>: twin axis j is the mirrored bone frame's column j of the mirror. </summary>
    private static Quaternion TwinRotation(Quaternion boneRotation, Matrix4x4 mirror)
    {
        Vector3 Axis(int j)
        {
            var column = new Vector3(mirror[0, j], mirror[1, j], mirror[2, j]);
            return Mirror(Vector3.Transform(column, boneRotation));
        }

        var x = Axis(0);
        var y = Axis(1);
        var z = Axis(2);
        var rotation = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Rows(x, y, z)));

        //the construction must give a real rotation, or the tests check nothing
        AssertClose(x, Vector3.Transform(Vector3.UnitX, rotation));
        AssertClose(y, Vector3.Transform(Vector3.UnitY, rotation));
        AssertClose(z, Vector3.Transform(Vector3.UnitZ, rotation));
        return rotation;
    }

    private static Matrix4x4 MirrorNamed(string name) => name switch
    {
        nameof(ZFlip) => ZFlip,
        nameof(YFlip) => YFlip,
        nameof(XFlip) => XFlip,
        nameof(Nitoukin) => Nitoukin,
        _ => Skewed,
    };

    private static Matrix4x4 Rows(Vector3 x, Vector3 y, Vector3 z)
        => new(
            x.X, x.Y, x.Z, 0,
            y.X, y.Y, y.Z, 0,
            z.X, z.Y, z.Z, 0,
            0, 0, 0, 1);

    private static Vector3 Mirror(Vector3 v)
        => new(-v.X, v.Y, v.Z);

    private static BoneTransform SampleEdit()
        => new()
        {
            Translation = new Vector3(0.05f, -0.12f, 0.3f),
            Rotation = new Vector3(25, -40, 70),
            Scaling = new Vector3(1.1f, 0.9f, 1.3f),
            ChildScaling = new Vector3(0.8f, 1.2f, 1f),
            PropagateTranslation = true,
            PropagateRotation = false,
            PropagateScale = true,
            ChildScalingIndependent = true,
        };

    private static BoneTransform RandomEdit(Random random)
        => new()
        {
            Translation = RandomVector(random, -0.5f, 0.5f),
            Rotation = new Vector3(RandomRange(random, -180, 180), RandomRange(random, -89, 89), RandomRange(random, -180, 180)),
            Scaling = RandomVector(random, 0.5f, 1.5f),
        };

    private static Quaternion RandomRotation(Random random)
        => Quaternion.Normalize(new Quaternion(RandomVector(random, -1, 1), RandomRange(random, -1, 1)));

    private static Vector3 RandomVector(Random random, float min, float max)
        => new(RandomRange(random, min, max), RandomRange(random, min, max), RandomRange(random, min, max));

    private static float RandomRange(Random random, float min, float max)
        => min + (float)random.NextDouble() * (max - min);

    private static void AssertSameTransform(BoneTransform expected, BoneTransform actual)
    {
        Assert.Equal(expected.Translation, actual.Translation);
        Assert.Equal(expected.Rotation, actual.Rotation);
        Assert.Equal(expected.Scaling, actual.Scaling);
        Assert.Equal(expected.ChildScaling, actual.ChildScaling);
        Assert.Equal(expected.PropagateTranslation, actual.PropagateTranslation);
        Assert.Equal(expected.PropagateRotation, actual.PropagateRotation);
        Assert.Equal(expected.PropagateScale, actual.PropagateScale);
        Assert.Equal(expected.ChildScalingIndependent, actual.ChildScalingIndependent);
    }

    private static void AssertSameRotation(Quaternion expected, Quaternion actual)
    {
        var dot = Math.Abs((double)Quaternion.Dot(Quaternion.Normalize(expected), Quaternion.Normalize(actual)));
        Assert.True(1 - dot < RotationTolerance, $"expected {expected}, got {actual} (1 - |dot| = {1 - dot})");
    }

    private static void AssertClose(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) < Tolerance, $"expected {expected}, got {actual}");

    private static void AssertClose(Matrix4x4 expected, Matrix4x4 actual)
    {
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 3; column++)
                Assert.True(MathF.Abs(expected[row, column] - actual[row, column]) < Tolerance, $"expected {expected}, got {actual}");
        }
    }
}
