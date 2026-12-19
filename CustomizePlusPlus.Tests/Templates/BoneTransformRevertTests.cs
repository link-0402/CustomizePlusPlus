using CustomizePlusPlus.Core.Data;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> What Revert re-adds when the bone was edited back to default and left the template, but the saved copy still has it. </summary>
public class BoneTransformRevertTests
{
    private static BoneTransform Saved()
        => new()
        {
            Translation = new Vector3(0.1f, 0, 0),
            Rotation = new Vector3(0, 30, 0),
            Scaling = new Vector3(1.5f, 1, 1),
            ChildScaling = new Vector3(0.5f, 1, 1),
            ChildScalingIndependent = true,
            PropagateTranslation = true,
            PropagateScale = true,
        };

    [Fact]
    public void WithOnlyAttribute_PositionBringsBackOnlyThePosition()
    {
        var restored = Saved().WithOnlyAttribute(BoneAttribute.Position);

        Assert.Equal(new Vector3(0.1f, 0, 0), restored.Translation);
        Assert.True(restored.PropagateTranslation);
        Assert.Equal(Vector3.Zero, restored.Rotation);
        Assert.Equal(Vector3.One, restored.Scaling);
        Assert.False(restored.PropagateScale);
        Assert.False(restored.ChildScalingIndependent);
        Assert.True(restored.IsEdited());
    }

    [Fact]
    public void WithOnlyAttribute_RotationBringsBackOnlyTheRotation()
    {
        var restored = Saved().WithOnlyAttribute(BoneAttribute.Rotation);

        Assert.Equal(new Vector3(0, 30, 0), restored.Rotation);
        Assert.False(restored.PropagateRotation);
        Assert.Equal(Vector3.Zero, restored.Translation);
        Assert.Equal(Vector3.One, restored.Scaling);
    }

    [Fact]
    public void WithOnlyAttribute_ScaleBringsTheChildScalingAlong()
    {
        var restored = Saved().WithOnlyAttribute(BoneAttribute.Scale);

        Assert.Equal(new Vector3(1.5f, 1, 1), restored.Scaling);
        Assert.True(restored.PropagateScale);
        Assert.Equal(new Vector3(0.5f, 1, 1), restored.ChildScaling);
        Assert.True(restored.ChildScalingIndependent);
        Assert.Equal(Vector3.Zero, restored.Translation);
        Assert.False(restored.PropagateTranslation);
    }

    [Fact]
    public void WithOnlyAttribute_AnAttributeAtDefaultGivesNoEdit()
    {
        //nothing to bring back, so Revert leaves the template alone
        var saved = new BoneTransform { Translation = new Vector3(0.1f, 0, 0) };

        Assert.False(saved.WithOnlyAttribute(BoneAttribute.Rotation).IsEdited(true));
        Assert.False(saved.WithOnlyAttribute(BoneAttribute.Scale).IsEdited(true));
    }
}
