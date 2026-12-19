using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Templates.Data;
using Xunit;
using Layer = CustomizePlusPlus.Profiles.TemplateStack.Layer;

namespace CustomizePlusPlus.Tests.Profiles;

/// <summary> Which row of a profile's template list each bone comes from, and what each row wins and loses. </summary>
public class TemplateStackTests
{
    private static Layer On(params string[] bones)
        => new(bones, true);

    private static Layer Off(params string[] bones)
        => new(bones, false);

    /// <summary>
    /// Stacks with the winners the armature's old binding loop gave, worked out by hand: the last enabled row with a bone
    /// wins it, and the bones are keyed in the order they are first met (a later win keeps the bone's place).
    /// </summary>
    public static TheoryData<Layer[], string[]> Stacks => new()
    {
        { Array.Empty<Layer>(), [] },
        { [On("a", "b")], ["a=0", "b=0"] },
        { [On("a", "b"), On("c")], ["a=0", "b=0", "c=1"] },
        { [On("a", "b", "c"), On("b"), On("c", "d")], ["a=0", "b=1", "c=2", "d=2"] },
        { [On("a", "b"), Off("a", "b"), On("b")], ["a=0", "b=2"] },
        { [Off("a"), On("b"), Off("b", "c")], ["b=1"] },
        { [On("a"), On(), On("a", "e")], ["a=2", "e=2"] },
        { [On("x", "y", "z"), On("z", "y", "x")], ["x=1", "y=1", "z=1"] },
    };

    [Theory]
    [MemberData(nameof(Stacks))]
    public void Winners_GiveTheLastEnabledRow_InFirstMetOrder(Layer[] layers, string[] expected)
        => Assert.Equal(expected, TemplateStack.Winners(layers).Select(pair => $"{pair.Key}={pair.Value}"));

    private static Template Make(params string[] bones)
    {
        var template = new Template { Name = "t" };
        foreach (var bone in bones)
            template.Bones[bone] = new BoneTransform();
        return template;
    }

    private static TemplateStack.Snapshot[] SnapshotOf(List<Template> templates, HashSet<Guid> disabled)
        => templates.Select(t => new TemplateStack.Snapshot(t, t.Bones.Count, !disabled.Contains(t.UniqueId))).ToArray();

    [Fact]
    public void StillMatches_NothingChanged_IsTrue()
    {
        List<Template> templates = [Make("a"), Make("b", "c")];
        HashSet<Guid> disabled = [templates[1].UniqueId];
        Assert.True(TemplateStack.StillMatches(SnapshotOf(templates, disabled), templates, disabled));
    }

    [Fact]
    public void StillMatches_MovedRows_IsFalse()
    {
        List<Template> templates = [Make("a"), Make("b")];
        HashSet<Guid> disabled = [];
        var snapshot = SnapshotOf(templates, disabled);
        templates.Reverse();
        Assert.False(TemplateStack.StillMatches(snapshot, templates, disabled));
    }

    [Fact]
    public void StillMatches_ToggledRow_IsFalse()
    {
        List<Template> templates = [Make("a"), Make("b")];
        HashSet<Guid> disabled = [];
        var snapshot = SnapshotOf(templates, disabled);
        disabled.Add(templates[0].UniqueId);
        Assert.False(TemplateStack.StillMatches(snapshot, templates, disabled));
    }

    [Fact]
    public void StillMatches_SwappedTemplate_IsFalse()
    {
        List<Template> templates = [Make("a"), Make("b")];
        HashSet<Guid> disabled = [];
        var snapshot = SnapshotOf(templates, disabled);
        templates[1] = Make("b");
        Assert.False(TemplateStack.StillMatches(snapshot, templates, disabled));
    }

    [Fact]
    public void StillMatches_AddedOrRemovedRow_IsFalse()
    {
        List<Template> templates = [Make("a")];
        HashSet<Guid> disabled = [];
        var snapshot = SnapshotOf(templates, disabled);
        templates.Add(Make("b"));
        Assert.False(TemplateStack.StillMatches(snapshot, templates, disabled));
    }

    [Fact]
    public void StillMatches_PrunedBone_IsFalse()
    {
        List<Template> templates = [Make("a", "b")];
        HashSet<Guid> disabled = [];
        var snapshot = SnapshotOf(templates, disabled);
        templates[0].Bones.Remove("b");
        Assert.False(TemplateStack.StillMatches(snapshot, templates, disabled));
    }

    [Fact]
    public void StillMatches_BoneSwappedForAnotherAtTheSameCount_IsTrue_SoItNeedsTheChangeEvent()
    {
        List<Template> templates = [Make("a", "b")];
        HashSet<Guid> disabled = [];
        var snapshot = SnapshotOf(templates, disabled);
        templates[0].Bones.Remove("b");
        templates[0].Bones["c"] = new BoneTransform();
        Assert.True(TemplateStack.StillMatches(snapshot, templates, disabled));
    }

    [Fact]
    public void NoOverlap_EveryRowWinsEverything()
    {
        var rows = TemplateStack.Resolve([On("a", "b"), On("c")]);
        Assert.Equal(2, rows[0].WonCount);
        Assert.Equal(1, rows[1].WonCount);
        Assert.All(rows, row => Assert.Empty(row.LostTo));
        Assert.All(rows, row => Assert.Empty(row.TakenFrom));
    }

    [Fact]
    public void PartialOverlap_TheLaterRowTakesTheSharedBones()
    {
        var rows = TemplateStack.Resolve([On("a", "b", "c"), On("b", "c", "d")]);
        Assert.Equal(1, rows[0].WonCount);
        Assert.Equal(2, rows[0].LostCount);
        Assert.Equal(["b", "c"], rows[0].LostTo[1]);
        Assert.Equal(3, rows[1].WonCount);
        Assert.Equal(["b", "c"], rows[1].TakenFrom[0]);
    }

    [Fact]
    public void FullOverlap_TheEarlierRowWinsNothing()
    {
        var rows = TemplateStack.Resolve([On("a", "b"), On("a", "b", "c")]);
        Assert.Equal(0, rows[0].WonCount);
        Assert.Equal(2, rows[0].LostCount);
        Assert.Equal([1], rows[0].LostTo.Keys);
    }

    [Fact]
    public void SeveralWinners_AreKeptApart_AndOnlyTheLastRowTakesABone()
    {
        var rows = TemplateStack.Resolve([On("a", "b", "c"), On("b"), On("c", "b")]);
        Assert.Equal(1, rows[0].WonCount);
        Assert.Equal([2], rows[0].LostTo.Keys);
        Assert.Equal(["b", "c"], rows[0].LostTo[2]);
        Assert.Equal(["b"], rows[1].LostTo[2]);
        Assert.Equal(0, rows[1].WonCount);
        Assert.Equal(["b", "c"], rows[2].TakenFrom[0]);
        Assert.Equal(["b"], rows[2].TakenFrom[1]);
    }

    [Fact]
    public void DisabledRows_NeitherWinNorLose_AndDontTakeFromOthers()
    {
        var rows = TemplateStack.Resolve([On("a", "b"), Off("a", "b", "c"), On("b")]);
        Assert.False(rows[1].Enabled);
        Assert.Equal(3, rows[1].BoneCount);
        Assert.Equal(0, rows[1].WonCount);
        Assert.Equal(0, rows[1].LostCount);
        Assert.Empty(rows[1].LostTo);
        Assert.Empty(rows[1].TakenFrom);
        Assert.Equal(["b"], rows[0].LostTo[2]);
        Assert.Equal(["b"], rows[2].TakenFrom[0]);
    }

    [Fact]
    public void TheSameTemplateTwice_TheLaterCopyWinsEveryBone()
    {
        var bones = new[] { "a", "b" };
        var rows = TemplateStack.Resolve([new Layer(bones, true), new Layer(bones, true)]);
        Assert.Equal(0, rows[0].WonCount);
        Assert.Equal(["a", "b"], rows[0].LostTo[1]);
        Assert.Equal(2, rows[1].WonCount);
    }

    [Fact]
    public void EmptyTemplate_HasNothingToWinOrLose()
    {
        var rows = TemplateStack.Resolve([On("a"), On(), On("a")]);
        Assert.Equal(0, rows[1].BoneCount);
        Assert.Equal(0, rows[1].LostCount);
        Assert.Empty(rows[1].LostTo);
        Assert.Empty(rows[1].TakenFrom);
    }
}
