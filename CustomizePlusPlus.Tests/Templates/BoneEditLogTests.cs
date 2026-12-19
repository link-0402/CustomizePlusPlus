using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using System.Collections.Immutable;
using System.Numerics;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

public class BoneEditLogTests
{
    private static readonly DateTimeOffset Time = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Diff_GivesOneChangePerChangedScalar()
    {
        var before = BoneEditLog.DefaultState;
        var after = before with { Scaling = new Vector3(1.2f, 1.2f, 1), PropagateScale = true };

        var entry = BoneEditLog.Diff(before, after, Time);

        Assert.NotNull(entry);
        Assert.Equal(
            new BoneFieldChange[]
            {
                new BoneFieldChange(BoneField.ScalingX, 1, 1.2f),
                new BoneFieldChange(BoneField.ScalingY, 1, 1.2f),
                new BoneFieldChange(BoneField.PropagateScale, 0, 1),
            },
            entry.Changes.ToArray());
        Assert.Equal(Time, entry.Time);
    }

    [Fact]
    public void Diff_IsNullWhenNothingChanged()
    {
        var state = BoneEditLog.DefaultState with { Translation = new Vector3(0, 0, 0.05f) };

        Assert.Null(BoneEditLog.Diff(state, state, Time));
    }

    [Fact]
    public void Sync_TreatsMissingBonesAsDefaultBothWays()
    {
        var edited = BoneEditLog.DefaultState with { Translation = new Vector3(0, 0, 0.05f) };
        var none = new Dictionary<string, BoneTransformState>();
        var withEdit = new Dictionary<string, BoneTransformState> { ["j_kao"] = edited };
        var withDefault = new Dictionary<string, BoneTransformState> { ["j_kao"] = BoneEditLog.DefaultState };

        var added = BoneEditLog.Sync(BoneEditLog.EmptyLogs, none, withEdit, Time);
        var removed = BoneEditLog.Sync(added, withEdit, none, Time);
        var unchanged = BoneEditLog.Sync(removed, withDefault, none, Time);

        Assert.Equal(new BoneFieldChange(BoneField.TranslationZ, 0, 0.05f), Assert.Single(added["j_kao"]).Changes.Single());
        Assert.Equal(new BoneFieldChange(BoneField.TranslationZ, 0.05f, 0), removed["j_kao"][1].Changes.Single());
        Assert.Same(removed, unchanged);
    }

    [Fact]
    public void RemoveEntry_LatestEntryRevertsToItsBefore()
    {
        var log = Log(
            Entry(new BoneFieldChange(BoneField.ScalingX, 1, 1.2f)),
            Entry(new BoneFieldChange(BoneField.ScalingX, 1.2f, 1.5f), new BoneFieldChange(BoneField.PropagateScale, 0, 1)));

        var result = BoneEditLog.RemoveEntry(log, 1, out var fieldsToWrite);

        Assert.Equal(new (BoneField, float)[] { (BoneField.ScalingX, 1.2f), (BoneField.PropagateScale, 0f) }, fieldsToWrite);
        Assert.Same(log[0], Assert.Single(result));
    }

    [Fact]
    public void RemoveEntry_LaterEditOfTheSameFieldWinsAndIsRelinked()
    {
        var log = Log(
            Entry(new BoneFieldChange(BoneField.ScalingX, 1, 1.2f)),
            Entry(new BoneFieldChange(BoneField.ScalingX, 1.2f, 1.5f)),
            Entry(new BoneFieldChange(BoneField.ScalingX, 1.5f, 2)));

        var result = BoneEditLog.RemoveEntry(log, 1, out var fieldsToWrite);

        Assert.Empty(fieldsToWrite);
        Assert.Equal(2, result.Count);
        Assert.Same(log[0], result[0]);
        Assert.Equal(new BoneFieldChange(BoneField.ScalingX, 1.2f, 2), result[1].Changes.Single());
    }

    [Fact]
    public void RemoveEntry_LaterEditOfAnotherFieldStaysAndRemovedFieldsRevert()
    {
        var log = Log(
            Entry(new BoneFieldChange(BoneField.TranslationZ, 0, 0.05f), new BoneFieldChange(BoneField.ScalingX, 1, 1.2f)),
            Entry(new BoneFieldChange(BoneField.ScalingX, 1.2f, 1.4f), new BoneFieldChange(BoneField.RotationX, 0, 10)));

        var result = BoneEditLog.RemoveEntry(log, 0, out var fieldsToWrite);

        Assert.Equal(new (BoneField, float)[] { (BoneField.TranslationZ, 0f) }, fieldsToWrite);
        Assert.Equal(
            new BoneFieldChange[]
            {
                new BoneFieldChange(BoneField.ScalingX, 1, 1.4f),
                new BoneFieldChange(BoneField.RotationX, 0, 10),
            },
            Assert.Single(result).Changes.ToArray());
    }

    [Fact]
    public void RemoveEntry_DropsALaterEntryLeftWithoutEffect()
    {
        var log = Log(
            Entry(new BoneFieldChange(BoneField.ScalingX, 1, 1.2f)),
            Entry(new BoneFieldChange(BoneField.ScalingX, 1.2f, 1)));

        var result = BoneEditLog.RemoveEntry(log, 0, out var fieldsToWrite);

        Assert.Empty(fieldsToWrite);
        Assert.Empty(result);
    }

    [Fact]
    public void NormalizeChildScaling_ResetsChildScalingOnlyWithoutScalePropagation()
    {
        var childScaled = BoneEditLog.DefaultState with { ChildScaling = new Vector3(1.5f, 1, 1), ChildScalingIndependent = true };
        var propagated = childScaled with { PropagateScale = true };

        Assert.Equal(BoneEditLog.DefaultState, BoneEditLog.NormalizeChildScaling(childScaled));
        Assert.Equal(propagated, BoneEditLog.NormalizeChildScaling(propagated));
    }

    [Fact]
    public void Set_WritesBackWhatGetReads()
    {
        var state = BoneEditLog.DefaultState;
        foreach (var field in Enum.GetValues<BoneField>())
        {
            var value = field >= BoneField.PropagateTranslation ? 1 : 2;
            var written = BoneEditLog.Set(state, field, value);

            Assert.Equal(value, BoneEditLog.Get(written, field));
            foreach (var other in Enum.GetValues<BoneField>().Where(x => x != field))
                Assert.Equal(BoneEditLog.Get(state, other), BoneEditLog.Get(written, other));
        }
    }

    [Fact]
    public void SnapshotEquality_IncludesTheLogsButBonesEqualDoesNot()
    {
        var bones = new Dictionary<string, BoneTransform> { ["j_kao"] = new() { Translation = new Vector3(1, 0, 0) } };
        var logs = BoneEditLog.EmptyLogs.SetItem("j_kao", Log(Entry(new BoneFieldChange(BoneField.TranslationX, 0, 1))));

        var withoutLogs = TemplateEditorSnapshot.Capture(bones);
        var withLogs = TemplateEditorSnapshot.Capture(bones, logs);

        Assert.NotEqual(withoutLogs, withLogs);
        Assert.True(withoutLogs.BonesEqual(withLogs));
        Assert.Equal(withLogs, TemplateEditorSnapshot.Capture(bones, logs));
    }

    [Fact]
    public void Summarize_GroupsAxesByAttribute()
    {
        var entry = Entry(
            new BoneFieldChange(BoneField.ScalingX, 1, 1.2f),
            new BoneFieldChange(BoneField.ScalingY, 1, 1.2f));

        Assert.Equal($"Scale X 1.000 {BoneEditLog.Arrow} 1.200, Y 1.000 {BoneEditLog.Arrow} 1.200", BoneEditLog.Summarize(entry, 3));
    }

    [Fact]
    public void Summarize_ShowsFlagsAsOnOrOff()
    {
        var entry = Entry(
            new BoneFieldChange(BoneField.TranslationZ, 0, 0.05f),
            new BoneFieldChange(BoneField.PropagateScale, 0, 1),
            new BoneFieldChange(BoneField.ChildScalingIndependent, 1, 0));

        Assert.Equal(
            $"Position Z 0.00 {BoneEditLog.Arrow} 0.05; Propagate scale on; Independent child scale off",
            BoneEditLog.Summarize(entry, 2));
    }

    [Fact]
    public void Summarize_ShowsRotationInTheInspectorsColumns()
    {
        //j_kao's rest rotation: local X forward, local Y down, local Z to the character's left; every column flips its field
        var kao = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            0, 0, 1, 0,
            0, -1, 0, 0,
            1, 0, 0, 0,
            0, 0, 0, 1));
        var rotation = RotationDisplay.FromReference(kao, BodySide.Centre);
        var entry = Entry(
            new BoneFieldChange(BoneField.RotationX, 0, 10),
            new BoneFieldChange(BoneField.RotationZ, 5, 0));

        Assert.Equal(
            $"Rotation Nod -5.0 {BoneEditLog.Arrow} 0.0, Turn 0.0 {BoneEditLog.Arrow} -10.0",
            BoneEditLog.Summarize(entry, 1, rotation));
    }

    [Fact]
    public void Summarize_WithoutABoneNamesTheBonesOwnAxes()
    {
        var entry = Entry(
            new BoneFieldChange(BoneField.RotationX, 0, 10),
            new BoneFieldChange(BoneField.RotationY, 0, -20));

        Assert.Equal(
            $"Rotation Around X 0.0 {BoneEditLog.Arrow} -20.0, Around Y 0.0 {BoneEditLog.Arrow} 10.0",
            BoneEditLog.Summarize(entry, 1));
    }

    [Fact]
    public void Summarize_ShowsValuesThatRoundToZeroWithoutASign()
    {
        var entry = Entry(new BoneFieldChange(BoneField.TranslationX, -0.00002f, 0.05f));

        Assert.Equal($"Position X 0.000 {BoneEditLog.Arrow} 0.050", BoneEditLog.Summarize(entry, 3));
    }

    private static ImmutableList<BoneEditEntry> Log(params BoneEditEntry[] entries)
        => entries.ToImmutableList();

    private static BoneEditEntry Entry(params BoneFieldChange[] changes)
        => new(changes.ToImmutableArray(), Time);
}
