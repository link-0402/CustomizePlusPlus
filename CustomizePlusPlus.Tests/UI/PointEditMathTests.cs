using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

public class PointEditMathTests
{
    private const float Tolerance = 1e-4f;
    private const float MinimumWeight = PointEditMath.DefaultMinimumWeight;

    [Fact]
    public void WeightShares_MostWeightedBoneFollowsFullyTheRestRelativeToIt()
    {
        //listed lighter first, the shares come back largest first
        var fit = PointEditMath.WeightShares([(1, 0.3f), (0, 0.7f)], MinimumWeight, []);

        Assert.Equal([0, 1], fit.Factors.Select(f => f.Bone));
        Assert.Equal(1f, fit.Factors[0].Factor, Tolerance);
        Assert.Equal(0.3f / 0.7f, fit.Factors[1].Factor, Tolerance);
        Assert.Equal(0.7f + 0.3f * 0.3f / 0.7f, fit.Follow, Tolerance);
        Assert.Empty(fit.LeftOut);
    }

    [Fact]
    public void WeightShares_SingleBoneFollowsFully()
    {
        var fit = PointEditMath.WeightShares([(3, 1f)], MinimumWeight, []);

        var (bone, factor) = Assert.Single(fit.Factors);
        Assert.Equal(3, bone);
        Assert.Equal(1f, factor, Tolerance);
        Assert.Equal(1f, fit.Follow, Tolerance);
    }

    [Fact]
    public void WeightShares_BoneUnderTheMinimumWeightIsAbsent()
    {
        var fit = PointEditMath.WeightShares([(0, 0.9f), (1, 0.07f), (2, 0.03f)], 0.05f, []);

        Assert.Equal([0, 1], fit.Factors.Select(f => f.Bone));
        Assert.Empty(fit.LeftOut);
    }

    [Fact]
    public void WeightShares_ExcludedBoneIsLeftOutAndTheRestSharedWithoutIt()
    {
        var fit = PointEditMath.WeightShares([(0, 0.6f), (1, 0.4f)], MinimumWeight, [true, false]);

        var (bone, factor) = Assert.Single(fit.Factors);
        Assert.Equal(1, bone);
        Assert.Equal(1f, factor, Tolerance);
        Assert.Equal(0.4f, fit.Follow, Tolerance);
        Assert.Equal([0], fit.LeftOut);
    }

    [Fact]
    public void WeightShares_MinimumWeightAboveEveryWeightKeepsTheMostWeightedBone()
    {
        var fit = PointEditMath.WeightShares([(1, 0.3f), (0, 0.4f), (2, 0.3f)], 0.5f, []);

        var (bone, factor) = Assert.Single(fit.Factors);
        Assert.Equal(0, bone);
        Assert.Equal(1f, factor, Tolerance);
        Assert.Equal(0.4f, fit.Follow, Tolerance);
        Assert.Empty(fit.LeftOut);
    }

    [Fact]
    public void WeightShares_ExcludedBoneAboveTheMinimumDoesNotHideALightBone()
    {
        //only the excluded bone passes the minimum weight, so the light bone is kept as the most weighted one not excluded
        var fit = PointEditMath.WeightShares([(0, 0.96f), (1, 0.04f)], 0.05f, [true, false]);

        var (bone, factor) = Assert.Single(fit.Factors);
        Assert.Equal(1, bone);
        Assert.Equal(1f, factor, Tolerance);
        Assert.Equal(0.04f, fit.Follow, Tolerance);
        Assert.Equal([0], fit.LeftOut);
    }

    [Fact]
    public void WeightShares_EveryBoneExcludedGivesNothing()
    {
        var fit = PointEditMath.WeightShares([(0, 0.6f), (1, 0.4f)], MinimumWeight, [true, true]);

        Assert.Empty(fit.Factors);
        Assert.Equal(0f, fit.Follow);
        Assert.Equal([0, 1], fit.LeftOut);
    }

    [Fact]
    public void WeightShares_NoWeightsGiveNothing()
    {
        var fit = PointEditMath.WeightShares([], MinimumWeight, []);

        Assert.Empty(fit.Factors);
        Assert.Equal(0f, fit.Follow);
        Assert.Empty(fit.LeftOut);
    }

    public static TheoryData<int> Modes
        => new() { (int)PointEditMode.Move, (int)PointEditMode.Rotate, (int)PointEditMode.Scale };

    [Theory]
    [MemberData(nameof(Modes))]
    public void EditBone_MovesTheBoneLikeTheShareOfTheGizmoAroundThePoint(int modeValue)
    {
        var mode = (PointEditMode)modeValue;
        var random = new Random(31 + modeValue);
        for (var i = 0; i < 300; ++i)
        {
            var (game, edit) = RandomSetup(random);
            var startPose = Apply(game, edit);
            var point = startPose.Position + RandomVector(random, -0.1f, 0.1f);
            var start = Matrix4x4.CreateTranslation(point);

            var delta = RandomVector(random, -0.2f, 0.2f);
            var axis = Vector3.Normalize(RandomVector(random, -1, 1));
            var angle = RandomRange(random, -3f, 3f);
            var k = RandomRange(random, 0.3f, 2.5f);
            var current = mode switch
            {
                PointEditMode.Rotate => Matrix4x4.CreateFromAxisAngle(axis, angle) * start,
                PointEditMode.Scale => Matrix4x4.CreateScale(k) * start,
                _ => Matrix4x4.CreateTranslation(point + delta),
            };
            var change = Change(mode, start, current);

            foreach (var factor in new[] { 0f, 0.4f, 1f })
            {
                var newEdit = EditBone(mode, change, factor, point, startPose, edit);
                if (factor == 0)
                {
                    Assert.Equal(edit, newEdit);
                    continue;
                }

                Func<Vector3, Vector3> expected = mode switch
                {
                    PointEditMode.Rotate => x => point + Vector3.Transform(x - point, Quaternion.CreateFromAxisAngle(axis, factor * angle)),
                    PointEditMode.Scale => x => point + (1 + factor * (k - 1)) * (x - point),
                    _ => x => x + factor * delta,
                };

                foreach (var local in SamplePoints)
                    AssertClose(expected(Vertex(game, edit, local)), Vertex(game, newEdit, local));
            }
        }
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(90, 0, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 0, 0, 90)]
    [InlineData(90, 0, 0, 0, 90, 0)]
    public void EditBone_PerAxisScaleIsExactForABoneLinedUpWithTheModelAxes(float gameYaw, float gamePitch, float gameRoll, float editYaw,
        float editPitch, float editRoll)
    {
        var random = new Random(3);
        var game = new Pose(new Vector3(0.1f, 1.2f, -0.05f), FromEulerDegrees(new Vector3(gameYaw, gamePitch, gameRoll)), new Vector3(1, 1.1f, 0.9f));
        var edit = new PointBoneEdit(new Vector3(0.02f, -0.01f, 0.03f), new Vector3(editYaw, editPitch, editRoll), new Vector3(1.2f, 0.8f, 1.1f));
        var startPose = Apply(game, edit);
        var point = startPose.Position + new Vector3(0.03f, -0.02f, 0.01f);
        var start = Matrix4x4.CreateTranslation(point);

        for (var i = 0; i < 50; ++i)
        {
            var k = RandomVector(random, 0.4f, 2f);
            var change = Change(PointEditMode.Scale, start, Matrix4x4.CreateScale(k) * start);
            foreach (var factor in new[] { 0.4f, 1f })
            {
                var newEdit = EditBone(PointEditMode.Scale, change, factor, point, startPose, edit);
                var scale = Vector3.One + factor * (k - Vector3.One);
                foreach (var local in SamplePoints)
                    AssertClose(point + scale * (Vertex(game, edit, local) - point), Vertex(game, newEdit, local));
            }
        }
    }

    [Fact]
    public void EditBone_UnmovedGizmoOrZeroShareKeepsTheStartEdit()
    {
        var edit = new PointBoneEdit(new Vector3(0.1f, 0.2f, 0.3f), new Vector3(12.3f, -45.6f, 78.9f), new Vector3(1.1f, 0.9f, 1.3f));
        var start = Matrix4x4.CreateTranslation(1, 2, 3);
        var position = new Vector3(1.01f, 2, 3);
        var rotation = Quaternion.CreateFromYawPitchRoll(0.3f, 0.2f, 0.1f);

        foreach (var mode in new[] { PointEditMode.Move, PointEditMode.Rotate, PointEditMode.Scale })
        {
            var still = Change(mode, start, start);
            Assert.False(still.Moved);
            Assert.Equal(edit, PointEditMath.EditBone(mode, still, 1, start.Translation, position, rotation, edit));
        }

        var moved = Change(PointEditMode.Move, start, Matrix4x4.CreateTranslation(1.5f, 2, 3));
        Assert.True(moved.Moved);
        Assert.Equal(edit, PointEditMath.EditBone(PointEditMode.Move, moved, 0, start.Translation, position, rotation, edit));
    }

    [Fact]
    public void MirrorPlan_BoneWithItsTwinOutsideTheSetWritesBoth()
    {
        var plan = PointEditMath.MirrorPlan([("j_a_l", 0.7f, "j_a_r"), ("j_kao", 0.4f, null)], true, _ => true);

        Assert.Equal([("j_a_l", (string?)"j_a_r"), ("j_kao", (string?)null)], plan);
    }

    [Fact]
    public void MirrorPlan_OfTwoTwinsTheLargerShareWritesBoth()
    {
        Assert.Equal([("j_a_r", (string?)"j_a_l")], PointEditMath.MirrorPlan([("j_a_l", 0.3f, "j_a_r"), ("j_a_r", 0.6f, "j_a_l")], true, _ => true));

        //a tie goes to the ordinal smaller name
        Assert.Equal([("j_a_l", (string?)"j_a_r")], PointEditMath.MirrorPlan([("j_a_r", 0.5f, "j_a_l"), ("j_a_l", 0.5f, "j_a_r")], true, _ => true));
    }

    [Fact]
    public void MirrorPlan_NeverMirrorsToATwinThatIsLeftOut()
    {
        //j_a_r is left out (say it propagates), so j_a_l writes only itself; j_b_r may still be mirrored to
        var plan = PointEditMath.MirrorPlan([("j_a_l", 0.7f, "j_a_r"), ("j_b_l", 0.5f, "j_b_r")], true, twin => twin != "j_a_r");

        Assert.Equal([("j_a_l", (string?)null), ("j_b_l", "j_b_r")], plan);
    }

    [Fact]
    public void Change_RotateFollowsTheTurnPast180And360Degrees()
    {
        var axis = Vector3.Normalize(new Vector3(0.3f, -0.8f, 0.5f));
        var point = new Vector3(0.1f, 1.4f, 0.05f);
        var start = Matrix4x4.CreateTranslation(point);
        var turn = new PointTurnTracker();
        var previous = new Dictionary<float, Quaternion>();

        for (var degrees = 0.5f; degrees <= 400; degrees += 0.5f)
        {
            var angle = degrees * MathF.PI / 180;
            var change = PointEditMath.Change(PointEditMode.Rotate, start, Matrix4x4.CreateFromAxisAngle(axis, angle) * start, ref turn);

            Assert.True(change.Moved, $"not moved at {degrees}°");
            //the tracked axis may be the opposite one with the opposite angle
            var signed = Vector3.Dot(change.Axis, axis) * change.Angle;
            Assert.True(MathF.Abs(signed - angle) < 1e-3f, $"angle {signed} at {degrees}°");

            foreach (var factor in new[] { 0.3f, 0.7f, 1f })
            {
                var share = PointEditMath.ShareTurn(change, factor);
                AssertSameRotation(Quaternion.CreateFromAxisAngle(axis, factor * angle), share);

                //continuous: a 0.5° step of the gizmo turns every bone by at most its share of it
                if (previous.TryGetValue(factor, out var last))
                    Assert.True(RotationAngle(share, last) < 0.6f * factor * MathF.PI / 180 + 1e-3f, $"jump at {degrees}° for share {factor}");

                previous[factor] = share;
            }
        }
    }

    [Fact]
    public void MirrorPlan_WithoutMirroringEveryBoneWritesOnlyItself()
    {
        var plan = PointEditMath.MirrorPlan([("j_a_l", 0.3f, "j_a_r"), ("j_a_r", 0.6f, "j_a_l"), ("j_b_l", 0.5f, "j_b_r")], false, _ => true);

        Assert.Equal([("j_a_l", (string?)null), ("j_a_r", null), ("j_b_l", null)], plan);
    }

    public static TheoryData<int> Projections
        => new() { 0, 1 };

    [Theory]
    [MemberData(nameof(Projections))]
    public void TryScreenRay_PassesThroughTheProjectedPoint(int projectionKind)
    {
        //the game's reversed-Z projection with an infinite far plane, made off-centre, or a conventional one
        var projection = projectionKind == 0
            ? new Matrix4x4 { M11 = 1.3f, M22 = 2.1f, M31 = 0.05f, M32 = -0.03f, M33 = 0, M34 = -1, M43 = 0.1f }
            : Matrix4x4.CreatePerspectiveFieldOfView(1.1f, 16f / 9f, 0.1f, 500f);
        var world = GizmoMath.World(new Vector3(40, 2, -25), Quaternion.CreateFromYawPitchRoll(0.8f, 0.1f, -0.05f), new Vector3(1.1f));
        var view = Matrix4x4.CreateLookAt(new Vector3(41.5f, 3.4f, -23), new Vector3(40, 3, -25), Vector3.UnitY);
        var modelView = world * view;
        var toClip = modelView * projection;
        var origin = new Vector2(10, 20);
        var size = new Vector2(1920, 1080);

        var random = new Random(11);
        for (var i = 0; i < 200; ++i)
        {
            var point = RandomVector(random, -0.4f, 0.4f) + new Vector3(0, 1.2f, 0);
            Assert.True(GizmoMath.Project(point, toClip, origin, size, out var screen));

            Assert.True(PointEditMath.TryScreenRay(screen, origin, size, modelView, projection, out var rayOrigin, out var rayDirection));

            var along = Vector3.Dot(point - rayOrigin, rayDirection);
            Assert.True(along > 0, "the point is behind the ray");
            var distance = Vector3.Distance(point, rayOrigin + along * rayDirection);
            Assert.True(distance < 1e-4f, $"the ray misses the point by {distance}");
        }
    }

    [Fact]
    public void TryScreenRay_RefusesAnOrthographicProjection()
        => Assert.False(PointEditMath.TryScreenRay(Vector2.Zero, Vector2.Zero, Vector2.One, Matrix4x4.Identity,
            Matrix4x4.CreateOrthographic(2, 2, 0.1f, 100), out _, out _));

    [Fact]
    public void RayTriangle_HitsBothFacesAndGivesTheCornerWeights()
    {
        Vector3 a = new(0, 0, 0), b = new(1, 0, 0), c = new(0, 1, 0);
        var origin = new Vector3(0.2f, 0.3f, 2);
        var direction = -Vector3.UnitZ;

        Assert.True(PointEditMath.RayTriangle(origin, direction, a, b, c, out var distance, out var barycentric));
        Assert.Equal(2f, distance, 1e-5f);
        AssertClose(new Vector3(0.5f, 0.2f, 0.3f), barycentric);

        //the back face, wound the other way
        Assert.True(PointEditMath.RayTriangle(origin, direction, a, c, b, out distance, out _));
        Assert.Equal(2f, distance, 1e-5f);

        //beside it, and behind the origin
        Assert.False(PointEditMath.RayTriangle(new Vector3(0.8f, 0.8f, 2), direction, a, b, c, out _, out _));
        Assert.False(PointEditMath.RayTriangle(origin, -direction, a, b, c, out _, out _));
    }

    [Fact]
    public void RayTriangle_HitsAMillimetreTriangle()
    {
        Vector3 a = new(0.1f, 1.5f, 0.05f), b = new(0.102f, 1.5f, 0.05f), c = new(0.1f, 1.502f, 0.05f);
        var target = (a + b + c) / 3;
        var origin = target + new Vector3(0.3f, 0.2f, 1.5f);

        Assert.True(PointEditMath.RayTriangle(origin, Vector3.Normalize(target - origin), a, b, c, out var distance, out _));
        Assert.Equal(Vector3.Distance(origin, target), distance, 1e-4f);
    }

    [Fact]
    public void NearestHit_KeepsTheNearestTriangle()
    {
        Vector3[] positions =
        [
            new(-1, -1, 0), new(1, -1, 0), new(0, 1, 0),
            new(-1, -1, 1), new(1, -1, 1), new(0, 1, 1),
            new(5, 5, 2), new(6, 5, 2), new(5, 6, 2),
        ];
        //the farther one first, and one the ray misses
        ushort[] indices = [0, 1, 2, 6, 7, 8, 3, 4, 5];

        PointHit? best = null;
        Assert.True(PointEditMath.NearestHit(new Vector3(0, 0, 3), -Vector3.UnitZ, positions, indices, 10, ref best));

        Assert.NotNull(best);
        Assert.Equal(16, best.Value.IndexOffset);
        Assert.Equal(2f, best.Value.Distance, 1e-5f);

        //an index past the positions is skipped, a farther hit doesn't replace the nearer one
        Assert.False(PointEditMath.NearestHit(new Vector3(0, 0, 3), -Vector3.UnitZ, positions, [0, 1, 2, 0, 1, 99], 0, ref best));
        Assert.Equal(16, best!.Value.IndexOffset);
    }

    private static readonly Vector3[] SamplePoints =
    [
        Vector3.Zero, new(0.1f, 0, 0), new(0, 0.15f, 0), new(0, 0, -0.12f), new(0.05f, -0.07f, 0.09f),
    ];

    private readonly record struct Pose(Vector3 Position, Quaternion Rotation, Vector3 Scale);

    /// <summary> Oracle: how Customize++ applies an edit to the game's model-space transform: scale, then R * qe, then t + rotate(te, R * qe). </summary>
    private static Pose Apply(Pose game, PointBoneEdit edit)
    {
        var rotation = game.Rotation * FromEulerDegrees(edit.Rotation);
        return new Pose(game.Position + Vector3.Transform(edit.Translation, rotation), rotation, game.Scale * edit.Scaling);
    }

    /// <summary> Where the edited bone puts a point given in its own scaled frame (the inverse bind already applied). </summary>
    private static Vector3 Vertex(Pose game, PointBoneEdit edit, Vector3 local)
    {
        var pose = Apply(game, edit);
        return pose.Position + Vector3.Transform(pose.Scale * local, pose.Rotation);
    }

    private static PointBoneEdit EditBone(PointEditMode mode, PointGizmoChange change, float factor, Vector3 point, Pose startPose,
        PointBoneEdit edit)
        => PointEditMath.EditBone(mode, change, factor, point, startPose.Position, startPose.Rotation, edit);

    private static (Pose Game, PointBoneEdit Edit) RandomSetup(Random random)
    {
        var game = new Pose(RandomVector(random, -1, 1), RandomRotation(random), RandomVector(random, 0.5f, 1.5f));
        var edit = new PointBoneEdit(
            RandomVector(random, -0.1f, 0.1f),
            new Vector3(RandomRange(random, -180, 180), RandomRange(random, -80, 80), RandomRange(random, -180, 180)),
            RandomVector(random, 0.6f, 1.6f));
        return (game, edit);
    }

    /// <summary> The change of a drag seen in one frame only, with a fresh turn tracker. </summary>
    private static PointGizmoChange Change(PointEditMode mode, Matrix4x4 start, Matrix4x4 current)
    {
        var turn = new PointTurnTracker();
        return PointEditMath.Change(mode, start, current, ref turn);
    }

    /// <summary> The angle of the rotation from <paramref name="a"/> to <paramref name="b"/>, radians. </summary>
    private static float RotationAngle(Quaternion a, Quaternion b)
    {
        var dot = MathF.Min(1, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))));
        return 2 * MathF.Acos(dot);
    }

    private static void AssertSameRotation(Quaternion expected, Quaternion actual)
        => Assert.True(RotationAngle(expected, actual) < 2e-3f, $"Rotations differ: expected {expected}, actual {actual}");

    private static Quaternion FromEulerDegrees(Vector3 degrees)
        => Quaternion.CreateFromYawPitchRoll(degrees.X * MathF.PI / 180, degrees.Y * MathF.PI / 180, degrees.Z * MathF.PI / 180);

    private static float RandomRange(Random random, float min, float max)
        => min + (float)random.NextDouble() * (max - min);

    private static Vector3 RandomVector(Random random, float min, float max)
        => new(RandomRange(random, min, max), RandomRange(random, min, max), RandomRange(random, min, max));

    private static Quaternion RandomRotation(Random random)
        => Quaternion.Normalize(new Quaternion(
            RandomRange(random, -1, 1), RandomRange(random, -1, 1), RandomRange(random, -1, 1), RandomRange(random, -1, 1)));

    private static void AssertClose(Vector3 expected, Vector3 actual)
        => Assert.True(Vector3.Distance(expected, actual) < Tolerance * MathF.Max(1, expected.Length()), $"Expected {expected}, actual {actual}");
}
