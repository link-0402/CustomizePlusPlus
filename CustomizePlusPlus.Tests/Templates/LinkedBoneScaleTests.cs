using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> Scale edits of the breast bones that also go to the IVCS breast bones. </summary>
public class LinkedBoneScaleTests
{
    [Theory]
    [InlineData("j_mune_l", "iv_c_mune_l")]
    [InlineData("j_mune_r", "iv_c_mune_r")]
    public void FollowerOf_BreastBonesLeadTheIvcsBreastBones(string leader, string follower)
        => Assert.Equal(follower, LinkedBoneScale.FollowerOf(leader));

    [Theory]
    [InlineData("iv_c_mune_l")]
    [InlineData("iv_c_mune_r")]
    [InlineData("j_kosi")]
    [InlineData("j_sebo_b")]
    public void FollowerOf_OtherBonesHaveNoFollower(string bone)
        => Assert.Null(LinkedBoneScale.FollowerOf(bone));

    [Fact]
    public void ScaleStateChanged_TrueWhenTheScaleChanges()
    {
        var after = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };

        Assert.True(LinkedBoneScale.ScaleStateChanged(new BoneTransform(), after));
        Assert.True(LinkedBoneScale.ScaleStateChanged(null, after));
        Assert.True(LinkedBoneScale.ScaleStateChanged(after, null));
    }

    [Fact]
    public void ScaleStateChanged_TrueWhenPropagateScaleToggles()
    {
        var before = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };
        var after = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1), PropagateScale = true };

        Assert.True(LinkedBoneScale.ScaleStateChanged(before, after));
    }

    [Fact]
    public void ScaleStateChanged_FalseWhenOnlyRotationOrTranslationChange()
    {
        var before = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };
        var after = new BoneTransform
        {
            Scaling = new Vector3(1.2f, 1, 1),
            Rotation = new Vector3(0, 30, 0),
            Translation = new Vector3(0.1f, 0, 0),
            PropagateRotation = true,
        };

        Assert.False(LinkedBoneScale.ScaleStateChanged(before, after));
    }

    [Fact]
    public void ScaleStateChanged_NullEqualsTheDefault()
    {
        Assert.False(LinkedBoneScale.ScaleStateChanged(null, new BoneTransform()));
        Assert.False(LinkedBoneScale.ScaleStateChanged(new BoneTransform(), null));
        Assert.False(LinkedBoneScale.ScaleStateChanged(null, null));
    }

    [Fact]
    public void FollowerTransform_CopiesTheScaleAndKeepsTheFollowersOtherValues()
    {
        var leader = new BoneTransform { Scaling = new Vector3(1.2f, 1.1f, 0.9f), Rotation = new Vector3(0, 0, 45) };
        var follower = new BoneTransform
        {
            Translation = new Vector3(0.1f, 0, 0),
            Rotation = new Vector3(0, 30, 0),
            Scaling = new Vector3(2, 2, 2),
            ChildScaling = new Vector3(0.5f, 1, 1),
            ChildScalingIndependent = true,
            PropagateTranslation = true,
            PropagateScale = true,
        };

        var result = LinkedBoneScale.FollowerTransform(leader, follower);

        Assert.NotSame(follower, result);
        Assert.Equal(new Vector3(1.2f, 1.1f, 0.9f), result.Scaling);
        Assert.Equal(new Vector3(0.1f, 0, 0), result.Translation);
        Assert.Equal(new Vector3(0, 30, 0), result.Rotation);
        Assert.Equal(new Vector3(0.5f, 1, 1), result.ChildScaling);
        Assert.True(result.ChildScalingIndependent);
        Assert.True(result.PropagateTranslation);
        Assert.True(result.PropagateScale);
        Assert.Equal(new Vector3(2, 2, 2), follower.Scaling);
    }

    [Fact]
    public void FollowerTransform_NoScaleWhenTheLeaderPropagatesIt()
    {
        //propagation already scales the follower, a child of the leader
        var leader = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1), PropagateScale = true };
        var follower = new BoneTransform { Scaling = new Vector3(1.5f, 1, 1) };

        Assert.Equal(Vector3.One, LinkedBoneScale.FollowerTransform(leader, follower).Scaling);
    }

    [Fact]
    public void FollowerTransform_NoScaleWhenTheLeaderIsAbsent()
    {
        var follower = new BoneTransform { Scaling = new Vector3(1.5f, 1, 1), Rotation = new Vector3(0, 30, 0) };

        var result = LinkedBoneScale.FollowerTransform(null, follower);

        Assert.Equal(Vector3.One, result.Scaling);
        Assert.Equal(new Vector3(0, 30, 0), result.Rotation);
    }

    [Fact]
    public void FollowerTransform_AnAbsentFollowerStartsFromTheDefault()
    {
        var leader = new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) };

        var result = LinkedBoneScale.FollowerTransform(leader, null);

        Assert.Equal(new Vector3(1.2f, 1, 1), result.Scaling);
        Assert.Equal(Vector3.Zero, result.Translation);
        Assert.Equal(Vector3.Zero, result.Rotation);
        Assert.False(result.PropagateScale);
    }
}
