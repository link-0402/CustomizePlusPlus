using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

/// <summary> An edit of the primary bone made to every selected bone, and which bones it writes. </summary>
public class MultiBoneEditTests
{
    private static readonly Dictionary<string, string> Twins = new()
    {
        ["j_mune_l"] = "j_mune_r",
        ["j_mune_r"] = "j_mune_l",
        ["iv_c_mune_l"] = "iv_c_mune_r",
        ["iv_c_mune_r"] = "iv_c_mune_l",
        ["j_ude_a_l"] = "j_ude_a_r",
        ["j_ude_a_r"] = "j_ude_a_l",
    };

    private static string? Mirroring(string bone)
        => Twins.GetValueOrDefault(bone);

    private static string? NotMirroring(string bone)
        => null;

    /// <summary> <see cref="MultiBoneEdit.Apply"/> as a value field calls it: the primary handed <paramref name="value"/> and <paramref name="propagate"/>. </summary>
    private static BoneTransform ApplyFields(BoneAttribute attribute, BoneTransform primaryStart, Vector3 value, bool propagate, BoneTransform boneStart,
        MultiBoneEdit.Kind kind = MultiBoneEdit.Kind.PerAxis)
    {
        var primaryNow = new BoneTransform(primaryStart);
        primaryNow.UpdateAttribute(attribute, value, propagate);
        return MultiBoneEdit.Apply(attribute, primaryStart, primaryNow, value, boneStart, kind);
    }

    /// <summary> The angle in degrees between two rotations given as euler degrees. </summary>
    private static float AngleBetween(Vector3 a, Vector3 b)
    {
        var dot = MathF.Abs(Quaternion.Dot(GizmoMath.FromEulerDegrees(a), GizmoMath.FromEulerDegrees(b)));
        return 2 * MathF.Acos(MathF.Min(1, dot)) * 180 / MathF.PI;
    }

    [Fact]
    public void Changed_PositionTakesTheSameDelta()
    {
        var result = MultiBoneEdit.Changed(BoneAttribute.Position, new Vector3(0.1f, 0, 0), new Vector3(0.3f, -0.1f, 0), new Vector3(1, 1, 1));

        Assert.Equal(1.2f, result.X, 5);
        Assert.Equal(0.9f, result.Y, 5);
        Assert.Equal(1f, result.Z);
    }

    [Fact]
    public void Changed_RotationTakesTheDeltaTheShortWayRound()
    {
        //179 to 181 handed over, or read back wrapped as -179: two degrees either way
        Assert.Equal(12f, MultiBoneEdit.Changed(BoneAttribute.Rotation, new Vector3(179, 0, 0), new Vector3(181, 0, 0), new Vector3(10, 0, 0)).X, 4);
        Assert.Equal(12f, MultiBoneEdit.Changed(BoneAttribute.Rotation, new Vector3(179, 0, 0), new Vector3(-179, 0, 0), new Vector3(10, 0, 0)).X, 4);
        Assert.Equal(-12f, MultiBoneEdit.Changed(BoneAttribute.Rotation, new Vector3(-179, 0, 0), new Vector3(179, 0, 0), new Vector3(-10, 0, 0)).X, 4);
    }

    [Fact]
    public void Changed_ScaleTakesTheSameRatioPerAxis()
    {
        var result = MultiBoneEdit.Changed(BoneAttribute.Scale, new Vector3(2, 1, 0.5f), new Vector3(3, 1, 1), new Vector3(1, 2, 4));

        Assert.Equal(1.5f, result.X, 5);
        Assert.Equal(2f, result.Y);
        Assert.Equal(8f, result.Z, 5);
    }

    [Fact]
    public void Changed_ScaleFallsBackToTheDeltaWhereThePrimaryStartedAtZero()
    {
        var result = MultiBoneEdit.Changed(BoneAttribute.Scale, new Vector3(0, 1, 1), new Vector3(0.5f, 1, 1), new Vector3(1.2f, 1, 1));

        Assert.Equal(1.7f, result.X, 5);
    }

    [Fact]
    public void Changed_AnAxisThePrimaryKeptStaysExactly()
    {
        var bone = new Vector3(0.123456f, -7.654321f, 3.3333333f);

        var result = MultiBoneEdit.Changed(BoneAttribute.Scale, new Vector3(1, 0, 2), new Vector3(1, 0, 3), bone);

        Assert.Equal(bone.X, result.X);
        Assert.Equal(bone.Y, result.Y);
    }

    [Fact]
    public void Apply_ChangesOnlyTheEditedAttribute()
    {
        var primaryStart = new BoneTransform { Translation = new Vector3(0.1f, 0, 0) };
        var boneStart = new BoneTransform
        {
            Translation = new Vector3(0, 0.2f, 0),
            Rotation = new Vector3(0, 30, 0),
            Scaling = new Vector3(1.5f, 1, 1),
            PropagateRotation = true,
        };

        var result = ApplyFields(BoneAttribute.Position, primaryStart, new Vector3(0.2f, 0, 0), false, boneStart);

        Assert.Equal(0.1f, result.Translation.X, 5);
        Assert.Equal(0.2f, result.Translation.Y, 5);
        Assert.Equal(new Vector3(0, 30, 0), result.Rotation);
        Assert.Equal(new Vector3(1.5f, 1, 1), result.Scaling);
        Assert.True(result.PropagateRotation);
        Assert.NotSame(boneStart, result);
        Assert.Equal(new Vector3(0, 0.2f, 0), boneStart.Translation);
    }

    [Fact]
    public void Apply_CarriesAPropagationToggleAndKeepsAnUntoggledOne()
    {
        var primaryStart = new BoneTransform();
        var propagating = new BoneTransform { PropagateTranslation = true };

        Assert.True(ApplyFields(BoneAttribute.Position, primaryStart, Vector3.Zero, true, new BoneTransform()).PropagateTranslation);
        Assert.True(ApplyFields(BoneAttribute.Position, primaryStart, new Vector3(0.1f, 0, 0), false, propagating).PropagateTranslation);
    }

    [Fact]
    public void Apply_NothingChangedHandsTheBoneBack()
    {
        var primaryStart = new BoneTransform { Scaling = new Vector3(2, 2, 2) };
        var boneStart = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1), Rotation = new Vector3(10, 0, 0) };

        var result = ApplyFields(BoneAttribute.Scale, primaryStart, new Vector3(2, 2, 2), false, boneStart);

        Assert.Equal(boneStart.Scaling, result.Scaling);
        Assert.Equal(boneStart.Rotation, result.Rotation);
    }

    [Fact]
    public void Apply_RotationWrapsPast180()
    {
        var primaryStart = new BoneTransform { Rotation = new Vector3(0, 0, 10) };
        var boneStart = new BoneTransform { Rotation = new Vector3(0, 0, 175) };

        var result = ApplyFields(BoneAttribute.Rotation, primaryStart, new Vector3(0, 0, 20), false, boneStart);

        Assert.Equal(-175f, result.Rotation.Z, 4);
    }

    [Fact]
    public void Turn_DoesNotJumpWhenThePrimaryCrossesPitch90()
    {
        //past pitch 90 the primary's euler angles read (yaw + 180, 180 - pitch, roll + 180): a per-angle delta would throw the bone around
        var primaryStart = new BoneTransform { Rotation = new Vector3(0, 87, 0) };
        var boneStart = new BoneTransform { Rotation = new Vector3(30, 20, 10) };
        Vector3? previous = null;
        for (var pitch = 87f; pitch <= 93f; pitch += 0.5f)
        {
            var primaryNow = new BoneTransform { Rotation = GizmoMath.ToEulerDegrees(GizmoMath.FromEulerDegrees(new Vector3(0, pitch, 0))) };
            var result = MultiBoneEdit.Apply(BoneAttribute.Rotation, primaryStart, primaryNow, primaryNow.Rotation, boneStart, MultiBoneEdit.Kind.Turn).Rotation;

            if (previous is { } before)
                Assert.True(AngleBetween(before, result) < 0.75f, $"pitch {pitch}: {before} -> {result}");
            previous = result;
        }

        //the primary itself would land where it is
        var reached = new BoneTransform { Rotation = new Vector3(180, 88, 180) };
        var same = MultiBoneEdit.Apply(BoneAttribute.Rotation, primaryStart, reached, reached.Rotation, primaryStart, MultiBoneEdit.Kind.Turn).Rotation;
        Assert.True(AngleBetween(reached.Rotation, same) < 0.01f);
    }

    [Fact]
    public void Turn_TurnsTheBoneInItsOwnFrame()
    {
        var primaryStart = new Vector3(10, 20, 30);
        var turn = GizmoMath.FromEulerDegrees(new Vector3(5, 0, 0));
        var primaryNow = GizmoMath.ToEulerDegrees(Quaternion.Multiply(GizmoMath.FromEulerDegrees(primaryStart), turn));
        var boneStart = new Vector3(-40, 10, 0);

        var result = MultiBoneEdit.Changed(BoneAttribute.Rotation, primaryStart, primaryNow, boneStart, MultiBoneEdit.Kind.Turn);

        var expected = GizmoMath.ToEulerDegrees(Quaternion.Multiply(GizmoMath.FromEulerDegrees(boneStart), turn));
        Assert.True(AngleBetween(expected, result) < 0.01f);
    }

    [Fact]
    public void Uniform_AllFieldScalesEveryAxisByOneRatio()
    {
        //the field showed 1 for a primary of (1, 2, 1); 1.001 is a ratio of 1.001 on every axis, not a skew
        var result = ApplyFields(BoneAttribute.Scale, new BoneTransform { Scaling = new Vector3(1, 2, 1) }, new Vector3(1.001f), false,
            new BoneTransform(), MultiBoneEdit.Kind.Uniform);
        Assert.Equal(1.001f, result.Scaling.X, 5);
        Assert.Equal(1.001f, result.Scaling.Y, 5);
        Assert.Equal(1.001f, result.Scaling.Z, 5);

        var even = ApplyFields(BoneAttribute.Scale, new BoneTransform { Scaling = new Vector3(2, 2, 2) }, new Vector3(3), false,
            new BoneTransform { Scaling = new Vector3(1, 2, 4) }, MultiBoneEdit.Kind.Uniform);
        Assert.Equal(new Vector3(1.5f, 3, 6), even.Scaling);
    }

    [Fact]
    public void Uniform_AllFieldFromZeroTakesTheDelta()
    {
        var result = ApplyFields(BoneAttribute.Scale, new BoneTransform { Scaling = Vector3.Zero }, new Vector3(0.5f), false,
            new BoneTransform { Scaling = new Vector3(1, 2, 1) }, MultiBoneEdit.Kind.Uniform);

        Assert.Equal(new Vector3(1.5f, 2.5f, 1.5f), result.Scaling);
    }

    [Fact]
    public void ChildScaling_TakesTheRatioOnBonesThatPropagateTheirScale()
    {
        var primaryStart = new BoneTransform { PropagateScale = true, ChildScalingIndependent = true, ChildScaling = new Vector3(2, 1, 1) };
        var primaryNow = new BoneTransform(primaryStart) { ChildScaling = new Vector3(3, 1, 1) };
        var propagating = new BoneTransform { PropagateScale = true, ChildScalingIndependent = true, ChildScaling = new Vector3(1, 1.2f, 1) };
        var plain = new BoneTransform { Scaling = new Vector3(1.1f, 1, 1) };

        var result = MultiBoneEdit.Apply(BoneAttribute.ChildScaling, primaryStart, primaryNow, primaryNow.ChildScaling, propagating);
        Assert.Equal(1.5f, result.ChildScaling.X, 5);
        Assert.Equal(1.2f, result.ChildScaling.Y, 5);

        var untouched = MultiBoneEdit.Apply(BoneAttribute.ChildScaling, primaryStart, primaryNow, primaryNow.ChildScaling, plain);
        Assert.Equal(Vector3.One, untouched.ChildScaling);
        Assert.False(untouched.ChildScalingIndependent);
    }

    [Fact]
    public void ChildScaling_UnlinkingStartsEachBoneFromItsOwnScale()
    {
        var primaryStart = new BoneTransform { PropagateScale = true, Scaling = new Vector3(2, 2, 2) };
        var primaryNow = new BoneTransform(primaryStart) { ChildScalingIndependent = true, ChildScaling = new Vector3(2, 2, 2) };
        var bone = new BoneTransform { PropagateScale = true, Scaling = new Vector3(1.3f, 1, 1) };

        var unlinked = MultiBoneEdit.Apply(BoneAttribute.ChildScaling, primaryStart, primaryNow, primaryNow.ChildScaling, bone);
        Assert.True(unlinked.ChildScalingIndependent);
        Assert.Equal(new Vector3(1.3f, 1, 1), unlinked.ChildScaling);

        var linked = MultiBoneEdit.Apply(BoneAttribute.ChildScaling, primaryNow, primaryStart, Vector3.One, unlinked);
        Assert.False(linked.ChildScalingIndependent);
        Assert.Equal(Vector3.One, linked.ChildScaling);
    }

    [Fact]
    public void PrimaryFirst_PutsThePrimaryFirstWithoutRepeats()
        => Assert.Equal(["b", "a", "c"], MultiBoneEdit.PrimaryFirst(["a", "b", "c", "a"], "b"));

    [Fact]
    public void Plan_MirrorsToAnUnselectedTwin()
    {
        var plan = MultiBoneEdit.Plan(["j_ude_a_l", "j_kao"], Mirroring);

        Assert.Equal([new MultiBoneEdit.Target("j_ude_a_l", "j_ude_a_r", false, false), new MultiBoneEdit.Target("j_kao", null, false, false)], plan);
    }

    [Fact]
    public void Plan_ASelectedTwinIsMirroredFromTheFirstOfThePair()
    {
        //while mirroring the pair stays symmetric: the first takes the change and mirrors it, whichever side is primary
        Assert.Equal([new MultiBoneEdit.Target("j_ude_a_l", "j_ude_a_r", false, false)], MultiBoneEdit.Plan(["j_ude_a_l", "j_ude_a_r"], Mirroring));
        Assert.Equal([new MultiBoneEdit.Target("j_ude_a_r", "j_ude_a_l", false, false), new MultiBoneEdit.Target("j_kao", null, false, false)],
            MultiBoneEdit.Plan(["j_ude_a_r", "j_kao", "j_ude_a_l"], Mirroring));
    }

    [Fact]
    public void Plan_ASelectedPairWithoutMirroringTakesTwoChanges()
    {
        var plan = MultiBoneEdit.Plan(["j_ude_a_l", "j_ude_a_r"], NotMirroring);

        Assert.All(plan, target => Assert.Null(target.Twin));
        Assert.Equal(["j_ude_a_l", "j_ude_a_r"], MultiBoneEdit.Writes(plan));
    }

    [Fact]
    public void Plan_ASelectedBreastPairWhileMirroringWritesEveryBoneOnce()
    {
        var plan = MultiBoneEdit.Plan(["j_mune_r", "j_mune_l", "iv_c_mune_l"], Mirroring);
        var writes = MultiBoneEdit.Writes(plan);

        Assert.Equal(writes.Count, writes.Distinct().Count());
        Assert.Equal(["iv_c_mune_l", "iv_c_mune_r", "j_mune_l", "j_mune_r"], writes.Order());
        Assert.Equal(new MultiBoneEdit.Target("j_mune_r", "j_mune_l", false, false), plan[0]);
    }

    [Fact]
    public void Plan_WithoutMirroringEachBoneIsAlone()
    {
        var plan = MultiBoneEdit.Plan(["j_ude_a_l", "j_ude_a_r"], NotMirroring);

        Assert.Equal(["j_ude_a_l", "j_ude_a_r"], MultiBoneEdit.Writes(plan));
    }

    [Fact]
    public void Plan_AScaleFollowerFollowsOnlyWhenNotSelected()
    {
        var alone = MultiBoneEdit.Plan(["j_mune_l"], NotMirroring);
        Assert.True(alone[0].LinkBone);
        Assert.Equal(["j_mune_l", "iv_c_mune_l"], MultiBoneEdit.Writes(alone));

        var both = MultiBoneEdit.Plan(["j_mune_l", "iv_c_mune_l"], NotMirroring);
        Assert.False(both[0].LinkBone);
        Assert.Equal(["j_mune_l", "iv_c_mune_l"], MultiBoneEdit.Writes(both));
    }

    [Fact]
    public void Plan_MirroredLeaderTakesItsTwinsFollowerAlong()
    {
        //a mirror writes the twin's whole transform, so even a move or turn can change its scale; its follower stays linked
        var plan = MultiBoneEdit.Plan(["j_mune_l"], Mirroring);

        Assert.Equal([new MultiBoneEdit.Target("j_mune_l", "j_mune_r", true, true)], plan);
        Assert.Equal(["j_mune_l", "j_mune_r", "iv_c_mune_l", "iv_c_mune_r"], MultiBoneEdit.Writes(plan));
    }

    [Fact]
    public void Plan_LeaderAndFollowerSelectedWhileMirroringWriteEveryBoneOnce()
    {
        //the twin's follower is reached by the twin's link and by the selected follower's mirror; the mirror writes it
        var plan = MultiBoneEdit.Plan(["j_mune_l", "iv_c_mune_l"], Mirroring);
        var writes = MultiBoneEdit.Writes(plan);

        Assert.Equal(writes.Count, writes.Distinct().Count());
        Assert.Equal(["iv_c_mune_l", "iv_c_mune_r", "j_mune_l", "j_mune_r"], writes.Order());
        Assert.Equal(new MultiBoneEdit.Target("j_mune_l", "j_mune_r", false, false), plan[0]);
        Assert.Equal(new MultiBoneEdit.Target("iv_c_mune_l", "iv_c_mune_r", false, false), plan[1]);
    }

    [Fact]
    public void Plan_AFollowerSelectedOnTheOtherSideIsNotFollowedToo()
    {
        //j_mune_r mirrors from j_mune_l and would take iv_c_mune_r along, which has its own edit
        var plan = MultiBoneEdit.Plan(["j_mune_l", "iv_c_mune_r"], Mirroring);
        var writes = MultiBoneEdit.Writes(plan);

        Assert.Equal(writes.Count, writes.Distinct().Count());
        Assert.Equal(["iv_c_mune_l", "iv_c_mune_r", "j_mune_l", "j_mune_r"], writes.Order());
    }

    [Fact]
    public void Plan_RepeatedBonesAreEditedOnce()
        => Assert.Single(MultiBoneEdit.Plan(["j_kao", "j_kao"], NotMirroring));

    [Fact]
    public void ResetOrder_PutsFollowersOfOthersLast()
    {
        Assert.Equal(["j_mune_l", "j_kao", "iv_c_mune_l"], MultiBoneEdit.ResetOrder(["iv_c_mune_l", "j_mune_l", "j_kao", "j_mune_l"]));
        Assert.Equal(["iv_c_mune_l", "j_kao"], MultiBoneEdit.ResetOrder(["iv_c_mune_l", "j_kao"]));
    }
}
