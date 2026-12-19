using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

public class GizmoMathTests
{
    private const float PositionTolerance = 1e-4f;
    private const double RotationTolerance = 1e-6; // 1 - |dot|, about 0.16 degrees

    [Fact]
    public void ToEulerDegrees_RoundTripsThroughYawPitchRoll()
    {
        var random = new Random(1234);
        for (var i = 0; i < 2000; i++)
        {
            var euler = new Vector3(
                RandomRange(random, -180, 180),
                RandomRange(random, -89, 89),
                RandomRange(random, -180, 180));

            AssertSameRotation(FromEulerDegrees(euler), FromEulerDegrees(GizmoMath.ToEulerDegrees(FromEulerDegrees(euler))));
        }
    }

    [Theory]
    [InlineData(0, 90, 0)]
    [InlineData(30, 90, 20)]
    [InlineData(-120, 90, 75)]
    [InlineData(0, -90, 0)]
    [InlineData(45, -90, -60)]
    [InlineData(170, -90, 170)]
    public void ToEulerDegrees_RoundTripsAtGimbalLock(float yaw, float pitch, float roll)
    {
        var q = FromEulerDegrees(new Vector3(yaw, pitch, roll));

        AssertSameRotation(q, FromEulerDegrees(GizmoMath.ToEulerDegrees(q)));
    }

    [Fact]
    public void Move_ChangesTranslationByTheLocalDragAndLandsOnTheDraggedPose()
    {
        var random = new Random(42);
        for (var i = 0; i < 500; i++)
        {
            var (game, edit) = RandomSetup(random);
            var startPose = Apply(game, edit);
            var start = GizmoMath.BoneMatrix(startPose.Position, startPose.Rotation);

            var d = RandomVector(random, -0.5f, 0.5f);
            var now = GizmoMath.BoneMatrix(startPose.Position + Vector3.Transform(d, startPose.Rotation), startPose.Rotation);

            var newEdit = edit with { Translation = GizmoMath.MovedTranslation(edit.Translation, startPose.Rotation, start, now) };
            var result = Apply(game, newEdit);

            AssertClose(edit.Translation + d, newEdit.Translation);
            AssertClose(now.Translation, result.Position);
            AssertSameRotation(startPose.Rotation, result.Rotation);
        }
    }

    [Fact]
    public void Rotate_LandsOnTheDraggedRotation()
    {
        var random = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var (game, edit) = RandomSetup(random);
            var startPose = Apply(game, edit);
            var start = GizmoMath.BoneMatrix(startPose.Position, startPose.Rotation);

            var delta = RandomRotation(random);
            var dragged = startPose.Rotation * delta;
            var now = GizmoMath.BoneMatrix(startPose.Position, dragged);

            var newEdit = edit with { Rotation = GizmoMath.RotatedRotation(edit.Rotation, startPose.Rotation, start, now) };
            var result = Apply(game, newEdit);

            AssertSameRotation(dragged, result.Rotation);
            // The stored translation is applied in the bone's new rotation, so a bone with a translation edit moves while it turns.
            AssertClose(game.Position + Vector3.Transform(edit.Translation, dragged), result.Position);
        }
    }

    [Fact]
    public void Scale_MultipliesScalingByTheDraggedRatio()
    {
        var random = new Random(99);
        for (var i = 0; i < 500; i++)
        {
            var (game, edit) = RandomSetup(random);
            var startPose = Apply(game, edit);
            var start = GizmoMath.BoneMatrix(startPose.Position, startPose.Rotation);

            var k = RandomVector(random, 0.2f, 3f);
            var now = Matrix4x4.CreateScale(k) * start;

            var newEdit = edit with { Scaling = GizmoMath.ScaledScaling(edit.Scaling, start, now) };
            var result = Apply(game, newEdit);

            AssertClose(edit.Scaling * k, newEdit.Scaling);
            AssertClose(startPose.Scale * k, result.Scale);
            AssertClose(startPose.Position, result.Position);
            AssertSameRotation(startPose.Rotation, result.Rotation);
        }
    }

    [Theory]
    [InlineData(0, 120, 0)] // |pitch| > 90, would come back as a different but equivalent triple
    [InlineData(12.3f, -45.6f, 78.9f)] // rounded to 0.1 degrees like values typed into the table
    [InlineData(-170, 89.9f, 33.3f)]
    public void NoOpDrag_ReturnsTheStartValuesUnchanged(float yaw, float pitch, float roll)
    {
        var random = new Random(5);
        for (var i = 0; i < 100; i++)
        {
            var (game, edit) = RandomSetup(random);
            edit = edit with { Rotation = new Vector3(yaw, pitch, roll) };
            var startPose = Apply(game, edit);
            var start = GizmoMath.BoneMatrix(startPose.Position, startPose.Rotation);

            foreach (var now in new[] { start, WithNoise(start, random, 1e-7f) })
            {
                Assert.Equal(edit.Translation, GizmoMath.MovedTranslation(edit.Translation, startPose.Rotation, start, now));
                Assert.Equal(edit.Rotation, GizmoMath.RotatedRotation(edit.Rotation, startPose.Rotation, start, now));
                Assert.Equal(edit.Scaling, GizmoMath.ScaledScaling(edit.Scaling, start, now));
            }
        }
    }

    [Fact]
    public void GizmoProjection_ReplacesDepthTermsOfPerspectiveAndKeepsOrthographic()
    {
        // reversed-Z, infinite far plane: M44 == 0
        var perspective = new Matrix4x4(
            1.5f, 0, 0, 0,
            0, 2f, 0, 0,
            0.1f, 0.2f, 0, -1,
            0, 0, 0.1f, 0);

        var result = GizmoMath.GizmoProjection(perspective, 0.1f, 1000f);
        Assert.Equal(-(1000f + 0.1f) / (1000f - 0.1f), result.M33);
        Assert.Equal(-(2 * 1000f * 0.1f) / (1000f - 0.1f), result.M43);
        Assert.Equal(perspective with { M33 = result.M33, M43 = result.M43 }, result);

        var fallbackFar = 0.1f * 100000f;
        var expectedM33 = -(fallbackFar + 0.1f) / (fallbackFar - 0.1f);
        var expectedM43 = -(2 * fallbackFar * 0.1f) / (fallbackFar - 0.1f);
        foreach (var far in new[] { 0.1f, 0.05f, float.PositiveInfinity, float.NaN })
        {
            var fallback = GizmoMath.GizmoProjection(perspective, 0.1f, far);
            Assert.Equal(expectedM33, fallback.M33);
            Assert.Equal(expectedM43, fallback.M43);
        }

        var orthographic = Matrix4x4.CreateOrthographic(10, 10, 0.1f, 100f);
        Assert.NotEqual(0, orthographic.M44);
        Assert.Equal(orthographic, GizmoMath.GizmoProjection(orthographic, 0.1f, 100f));
    }

    [Fact]
    public void Project_PointInFrontLandsOnScreenAndPointBehindIsRejected()
    {
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, 0.1f, 100f);
        var toClip = Matrix4x4.Identity * projection;
        var origin = new Vector2(10, 20);
        var size = new Vector2(800, 800);

        Assert.True(GizmoMath.Project(new Vector3(0, 0, -5), toClip, origin, size, out var center));
        AssertClose(new Vector2(410, 420), center);

        Assert.True(GizmoMath.Project(new Vector3(1, 1, -5), toClip, origin, size, out var upRight));
        AssertClose(new Vector2(10 + 1.2f * 0.5f * 800, 20 + 0.8f * 0.5f * 800), upRight);

        Assert.False(GizmoMath.Project(new Vector3(0, 0, 5), toClip, origin, size, out _));
    }

    private readonly record struct Pose(Vector3 Position, Quaternion Rotation, Vector3 Scale);

    private readonly record struct Edit(Vector3 Translation, Vector3 Rotation, Vector3 Scaling);

    /// <summary> Oracle: how Customize++ applies an edit to the game's model-space transform. </summary>
    private static Pose Apply(Pose game, Edit edit)
    {
        var rotation = Quaternion.Multiply(game.Rotation, FromEulerDegrees(edit.Rotation));
        return new Pose(
            game.Position + Vector3.Transform(edit.Translation, rotation),
            rotation,
            game.Scale * edit.Scaling);
    }

    private static (Pose Game, Edit Edit) RandomSetup(Random random)
    {
        var game = new Pose(RandomVector(random, -1, 1), RandomRotation(random), RandomVector(random, 0.5f, 1.5f));
        var edit = new Edit(
            RandomVector(random, -0.3f, 0.3f),
            new Vector3(RandomRange(random, -180, 180), RandomRange(random, -89, 89), RandomRange(random, -180, 180)),
            RandomVector(random, 0.5f, 2f));
        return (game, edit);
    }

    /// <summary> Oracle: how Customize++ turns the stored euler degrees into a quaternion (X yaw, Y pitch, Z roll). </summary>
    private static Quaternion FromEulerDegrees(Vector3 degrees)
        => Quaternion.CreateFromYawPitchRoll(degrees.X * MathF.PI / 180, degrees.Y * MathF.PI / 180, degrees.Z * MathF.PI / 180);

    private static float RandomRange(Random random, float min, float max)
        => min + (float)random.NextDouble() * (max - min);

    private static Vector3 RandomVector(Random random, float min, float max)
        => new(RandomRange(random, min, max), RandomRange(random, min, max), RandomRange(random, min, max));

    private static Matrix4x4 WithNoise(Matrix4x4 matrix, Random random, float amount)
    {
        for (var row = 0; row < 4; row++)
        {
            for (var column = 0; column < 3; column++)
                matrix[row, column] += RandomRange(random, -amount, amount);
        }

        return matrix;
    }

    private static Quaternion RandomRotation(Random random)
        => Quaternion.Normalize(new Quaternion(
            RandomRange(random, -1, 1), RandomRange(random, -1, 1), RandomRange(random, -1, 1), RandomRange(random, -1, 1)));

    private static void AssertSameRotation(Quaternion expected, Quaternion actual)
    {
        var a = Quaternion.Normalize(expected);
        var b = Quaternion.Normalize(actual);
        var dot = Math.Abs((double)a.X * b.X + (double)a.Y * b.Y + (double)a.Z * b.Z + (double)a.W * b.W);
        Assert.True(1 - dot < RotationTolerance, $"Rotations differ: expected {expected}, actual {actual}, |dot| {dot}");
    }

    private static void AssertClose(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) < PositionTolerance * MathF.Max(1, expected.Length()),
            $"Expected {expected}, actual {actual}");

    private static void AssertClose(Vector2 expected, Vector2 actual)
        => Assert.True(Vector2.Distance(expected, actual) < 1e-2f, $"Expected {expected}, actual {actual}");
}
