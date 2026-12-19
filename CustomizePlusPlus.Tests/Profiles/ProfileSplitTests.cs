using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Templates.Data;
using System.Numerics;
using Xunit;
using BoneFamily = CustomizePlusPlus.Core.Data.BoneData.BoneFamily;

namespace CustomizePlusPlus.Tests.Profiles;

/// <summary> Which bones a split takes from a profile's templates, and the names it gives. </summary>
public class ProfileSplitTests
{
    private const string Brow = "j_f_mayu_l";
    private const string Breast = "j_mune_l";
    private const string Leg = "j_asi_a_l";
    private const string Root = "n_root";
    private const string Unknown = "made_up_bone";

    private static BoneTransform Scaled(float x)
        => new() { Scaling = new Vector3(x, 1, 1) };

    private static Template Make(string name, params string[] bones)
    {
        var template = new Template { Name = name };
        for (var i = 0; i < bones.Length; ++i)
            template.Bones[bones[i]] = Scaled(1.1f + i * 0.1f);
        return template;
    }

    private static HashSet<BoneFamily> Families(params BoneFamily[] families)
        => new(families);

    [Fact]
    public void FixtureBones_HaveTheFamiliesTheTestsExpect()
    {
        Assert.Equal(BoneFamily.Face, BoneData.GetBoneFamily(Brow));
        Assert.Equal(BoneFamily.Chest, BoneData.GetBoneFamily(Breast));
        Assert.Equal(BoneFamily.Legs, BoneData.GetBoneFamily(Leg));
        Assert.Equal(BoneFamily.Root, BoneData.GetBoneFamily(Root));
        Assert.Equal(BoneFamily.Unknown, BoneData.GetBoneFamily(Unknown));
    }

    [Fact]
    public void Plan_TakesOnlyBonesOfTheChosenFamilies()
    {
        var body = Make("Body", Brow, Breast, Leg);

        var part = Assert.Single(ProfileSplit.Plan([body], Families(BoneFamily.Face, BoneFamily.Legs)));

        Assert.Same(body, part.Source);
        Assert.Equal(new[] { Brow, Leg }.Order(), part.Taken.Keys.Order());
        Assert.Equal(new[] { Breast }, part.Remaining.Keys);
        Assert.Equal(new[] { BoneFamily.Face, BoneFamily.Legs }, part.Families);
        Assert.Equal(body.Bones[Brow].Scaling, part.Taken[Brow].Scaling);
    }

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
    public void Plan_CopiesTheTransforms()
    {
        var body = new Template { Name = "Body" };
        body.Bones[Brow] = Full();
        body.Bones[Breast] = Full();

        var part = Assert.Single(ProfileSplit.Plan([body], Families(BoneFamily.Face)));
        Assert.NotSame(body.Bones[Brow], part.Taken[Brow]);
        Assert.NotSame(body.Bones[Breast], part.Remaining[Breast]);
        AssertSameValues(Full(), part.Taken[Brow]);
        AssertSameValues(Full(), part.Remaining[Breast]);

        var brow = body.Bones[Brow].Scaling;
        var breast = body.Bones[Breast].Scaling;
        part.Taken[Brow].Scaling = new Vector3(3, 3, 3);
        part.Remaining[Breast].Scaling = new Vector3(4, 4, 4);
        part.Taken.Remove(Brow);
        part.Remaining.Clear();

        Assert.Equal(2, body.Bones.Count);
        Assert.Equal(brow, body.Bones[Brow].Scaling);
        Assert.Equal(breast, body.Bones[Breast].Scaling);
    }

    [Fact]
    public void Plan_LeavesOutTemplatesWithoutMatchingBonesAndKeepsOrder()
    {
        var legs = Make("Legs", Leg);
        var chest = Make("Chest", Breast);
        var face = Make("Face", Brow, Leg);

        var parts = ProfileSplit.Plan([legs, chest, face], Families(BoneFamily.Legs));

        Assert.Equal(new[] { legs, face }, parts.Select(p => p.Source));
        Assert.Empty(parts[0].Remaining);
        Assert.Equal(new[] { Brow }, parts[1].Remaining.Keys);
    }

    [Fact]
    public void Plan_RootAndUnknownCanBeSplit()
    {
        var body = Make("Body", Root, Unknown, Breast);

        var part = Assert.Single(ProfileSplit.Plan([body], Families(BoneFamily.Unknown, BoneFamily.Root)));

        Assert.Equal(new[] { Root, Unknown }.Order(), part.Taken.Keys.Order());
        Assert.Equal(new[] { BoneFamily.Root, BoneFamily.Unknown }, part.Families);
    }

    [Fact]
    public void Plan_NothingMatchingGivesNoParts()
        => Assert.Empty(ProfileSplit.Plan([Make("Body", Breast)], Families(BoneFamily.Face)));

    [Fact]
    public void CountFamilies_CountsEveryTemplateBoneInFamilyOrder()
    {
        var first = Make("First", Leg, Brow, Breast);
        var second = Make("Second", Leg, Unknown);

        var counts = ProfileSplit.CountFamilies([first, second]);

        Assert.Equal(new[] { (BoneFamily.Face, 1), (BoneFamily.Chest, 1), (BoneFamily.Legs, 2), (BoneFamily.Unknown, 1) }, counts);
    }

    [Theory]
    [InlineData(2, true, false, ProfileSplit.SourceAction.Swap)]
    [InlineData(2, false, true, ProfileSplit.SourceAction.Swap)]
    [InlineData(2, true, true, ProfileSplit.SourceAction.Swap)]
    [InlineData(0, false, false, ProfileSplit.SourceAction.Remove)]
    [InlineData(0, true, false, ProfileSplit.SourceAction.Remove)]
    [InlineData(0, false, true, ProfileSplit.SourceAction.Remove)]
    [InlineData(0, true, true, ProfileSplit.SourceAction.Remove)]
    [InlineData(2, false, false, ProfileSplit.SourceAction.InPlace)]
    public void DecideSourceAction_PicksTheBranch(int remaining, bool writeProtected, bool shared, ProfileSplit.SourceAction expected)
        => Assert.Equal(expected, ProfileSplit.DecideSourceAction(remaining, writeProtected, shared));

    [Fact]
    public void Names_ListFamiliesInFamilyOrder()
    {
        Assert.Equal("Body (Face, Chest)", ProfileSplit.TemplateName("Body", [BoneFamily.Chest, BoneFamily.Face]));
        Assert.Equal("Body (rest)", ProfileSplit.RestTemplateName("Body"));
        Assert.Equal("Mine - Face, Legs", ProfileSplit.ProfileName("Mine", Families(BoneFamily.Legs, BoneFamily.Face)));
        Assert.Equal("Mine", ProfileSplit.ProfileName("Mine", Families()));
    }
}
