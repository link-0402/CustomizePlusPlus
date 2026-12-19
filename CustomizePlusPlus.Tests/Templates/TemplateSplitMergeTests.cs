using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> Which bones a template split takes, and how a merge combines templates per attribute. </summary>
public class TemplateSplitMergeTests
{
    private const string Brow = "j_f_mayu_l";
    private const string Breast = "j_mune_l";
    private const string Leg = "j_asi_a_l";

    private static Template Make(string name, params (string Bone, BoneTransform Transform)[] bones)
    {
        var template = new Template { Name = name };
        foreach (var (bone, transform) in bones)
            template.Bones[bone] = transform;
        return template;
    }

    private static BoneTransform Moved(float x)
        => new() { Translation = new Vector3(x, 0, 0) };

    private static BoneTransform Turned(float y)
        => new() { Rotation = new Vector3(0, y, 0) };

    private static BoneTransform Scaled(float x)
        => new() { Scaling = new Vector3(x, 1, 1) };

    private static BoneTransform Full()
        => new()
        {
            Translation = new Vector3(0.1f, 0, 0),
            Rotation = new Vector3(0, 30, 0),
            Scaling = new Vector3(1.5f, 1, 1),
            ChildScaling = new Vector3(0.5f, 1, 1),
            ChildScalingIndependent = true,
            PropagateTranslation = true,
            PropagateRotation = true,
            PropagateScale = true,
        };

    private static void AssertSameValues(BoneTransform expected, BoneTransform actual)
    {
        Assert.Equal(expected.Translation, actual.Translation);
        Assert.Equal(expected.Rotation, actual.Rotation);
        Assert.Equal(expected.Scaling, actual.Scaling);
        Assert.Equal(expected.ChildScaling, actual.ChildScaling);
        Assert.Equal(expected.ChildScalingIndependent, actual.ChildScalingIndependent);
        Assert.Equal(expected.PropagateTranslation, actual.PropagateTranslation);
        Assert.Equal(expected.PropagateRotation, actual.PropagateRotation);
        Assert.Equal(expected.PropagateScale, actual.PropagateScale);
    }

    [Fact]
    public void Split_TakesOnlyChosenBonesTheTemplateHas()
    {
        var body = Make("Body", (Brow, Scaled(1.1f)), (Breast, Scaled(1.2f)), (Leg, Scaled(1.3f)));

        var taken = TemplateSplitMerge.Split(body, [Brow, Leg, "made_up_bone"]);

        Assert.Equal(new[] { Brow, Leg }.Order(), taken.Keys.Order());
        Assert.Equal(3, body.Bones.Count);
    }

    [Fact]
    public void Split_CopiesTheTransforms()
    {
        var body = Make("Body", (Brow, Full()));

        var taken = TemplateSplitMerge.Split(body, [Brow]);

        Assert.NotSame(body.Bones[Brow], taken[Brow]);
        AssertSameValues(Full(), taken[Brow]);

        taken[Brow].Scaling = new Vector3(3, 3, 3);
        Assert.Equal(new Vector3(1.5f, 1, 1), body.Bones[Brow].Scaling);
    }

    [Fact]
    public void Merge_DisjointBonesAreAllKept()
    {
        var first = Make("First", (Brow, Scaled(1.1f)));
        var second = Make("Second", (Breast, Scaled(1.2f)), (Leg, Moved(0.2f)));

        var (bones, conflicts) = TemplateSplitMerge.Merge([first, second]);

        Assert.Equal(new[] { Brow, Breast, Leg }.Order(), bones.Keys.Order());
        Assert.Equal(new Vector3(1.1f, 1, 1), bones[Brow].Scaling);
        Assert.Equal(new Vector3(0.2f, 0, 0), bones[Leg].Translation);
        Assert.Empty(conflicts);
    }

    [Fact]
    public void Merge_CombinesDifferentAttributesOfOneBone()
    {
        var first = Make("First", (Brow, Moved(0.2f)));
        var second = Make("Second", (Brow, Scaled(1.4f)));
        var third = Make("Third", (Brow, Turned(20)));

        var (bones, conflicts) = TemplateSplitMerge.Merge([first, second, third]);

        var brow = Assert.Single(bones).Value;
        Assert.Equal(new Vector3(0.2f, 0, 0), brow.Translation);
        Assert.Equal(new Vector3(1.4f, 1, 1), brow.Scaling);
        Assert.Equal(new Vector3(0, 20, 0), brow.Rotation);
        Assert.Empty(conflicts);
    }

    [Fact]
    public void Merge_FirstTemplateWinsAConflict()
    {
        var first = Make("First", (Brow, Scaled(1.1f)));
        var second = Make("Second", (Brow, new BoneTransform { Scaling = new Vector3(2, 1, 1), Translation = new Vector3(0.3f, 0, 0) }));

        var (bones, conflicts) = TemplateSplitMerge.Merge([first, second]);

        Assert.Equal(new Vector3(1.1f, 1, 1), bones[Brow].Scaling);
        Assert.Equal(new Vector3(0.3f, 0, 0), bones[Brow].Translation);
        Assert.Equal(new[] { (Brow, BoneAttribute.Scale) }, conflicts);
    }

    [Fact]
    public void Merge_ReportsAConflictOnceForManyTemplates()
    {
        var (bones, conflicts) = TemplateSplitMerge.Merge([
            Make("First", (Brow, Turned(10))),
            Make("Second", (Brow, Turned(20))),
            Make("Third", (Brow, Turned(30))),
        ]);

        Assert.Equal(new Vector3(0, 10, 0), bones[Brow].Rotation);
        Assert.Equal(new[] { (Brow, BoneAttribute.Rotation) }, conflicts);
    }

    [Fact]
    public void Merge_PropagationAloneCountsAsAnEdit()
    {
        var first = Make("First", (Brow, new BoneTransform { Scaling = new Vector3(1.2f, 1, 1), PropagateTranslation = true }));
        var second = Make("Second", (Brow, Moved(0.3f)));

        var (bones, conflicts) = TemplateSplitMerge.Merge([first, second]);

        Assert.Equal(Vector3.Zero, bones[Brow].Translation);
        Assert.True(bones[Brow].PropagateTranslation);
        Assert.Equal(new[] { (Brow, BoneAttribute.Position) }, conflicts);
    }

    [Fact]
    public void Merge_ChildScalingGoesWithTheScale()
    {
        //without propagation, as UpdateAttribute(Scale) would reset the child scaling then
        var scaled = new BoneTransform
        {
            Scaling = new Vector3(1.5f, 1, 1),
            ChildScaling = new Vector3(0.5f, 1, 1),
            ChildScalingIndependent = true,
        };
        var childOnly = new BoneTransform { ChildScaling = new Vector3(0.7f, 1, 1), ChildScalingIndependent = true };
        var first = Make("First", (Brow, scaled), (Breast, childOnly));
        var second = Make("Second", (Brow, Moved(0.1f)), (Breast, Scaled(1.3f)));

        var (bones, conflicts) = TemplateSplitMerge.Merge([first, second]);

        Assert.Equal(new Vector3(1.5f, 1, 1), bones[Brow].Scaling);
        Assert.Equal(new Vector3(0.5f, 1, 1), bones[Brow].ChildScaling);
        Assert.True(bones[Brow].ChildScalingIndependent);
        Assert.Equal(new Vector3(0.1f, 0, 0), bones[Brow].Translation);

        Assert.Equal(Vector3.One, bones[Breast].Scaling);
        Assert.Equal(new Vector3(0.7f, 1, 1), bones[Breast].ChildScaling);
        Assert.Equal(new[] { (Breast, BoneAttribute.Scale) }, conflicts);
    }

    [Fact]
    public void Merge_NeverSharesTransformsWithTheSources()
    {
        var first = Make("First", (Brow, Full()));
        var second = Make("Second", (Breast, Full()));

        var (bones, _) = TemplateSplitMerge.Merge([first, second]);

        Assert.NotSame(first.Bones[Brow], bones[Brow]);
        Assert.NotSame(second.Bones[Breast], bones[Breast]);
        AssertSameValues(Full(), bones[Brow]);
        AssertSameValues(Full(), bones[Breast]);

        bones[Brow].Scaling = new Vector3(3, 3, 3);
        bones[Breast].Translation = new Vector3(0.9f, 0, 0);
        Assert.Equal(new Vector3(1.5f, 1, 1), first.Bones[Brow].Scaling);
        Assert.Equal(new Vector3(0.1f, 0, 0), second.Bones[Breast].Translation);
    }

    [Fact]
    public void Merge_LeavesOutBonesWithoutEdits()
    {
        var first = Make("First", (Brow, new BoneTransform { Rotation = new Vector3(0, 0.05f, 0) }), (Leg, Scaled(1.1f)));

        var (bones, _) = TemplateSplitMerge.Merge([first]);

        Assert.Equal(new[] { Leg }, bones.Keys);
    }
}
