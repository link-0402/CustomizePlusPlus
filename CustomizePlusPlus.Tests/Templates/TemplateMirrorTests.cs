using System.Numerics;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Events;
using Xunit;
using Type = CustomizePlusPlus.Templates.Events.TemplateChanged.Type;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> Customize+'s template list mirrored into ours: identity per id, updates in place, and the events they amount to. </summary>
public class TemplateMirrorTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly DateTimeOffset Date = new(2026, 12, 19, 0, 0, 0, TimeSpan.Zero);

    private static CplusBoneData Bone(float scale)
        => new(Vector3.Zero, Vector3.Zero, new Vector3(scale, 1, 1), Vector3.One, false, false, false, false);

    private static CplusTemplateData Data(Guid id, string name, string folder = "", bool locked = false, params (string Name, float Scale)[] bones)
        => new(id, name, bones.ToDictionary(b => b.Name, b => Bone(b.Scale)), locked, 0, Date, Date,
            folder.Length == 0 ? name : $"{folder}/{name}", folder);

    private static Type[] Types(TemplateMirror.Result result)
        => result.Events.Select(e => e.Type).ToArray();

    [Fact]
    public void ApplyAll_CreatesTemplatesInCustomizePlusOrder_WithTheirData()
    {
        var mirror = new TemplateMirror();

        var result = mirror.ApplyAll([Data(A, "Body", "Me", true, ("j_mune_l", 1.2f)), Data(B, "Face")]);

        Assert.Equal(new[] { Type.Created, Type.Created }, Types(result));
        Assert.True(result.TreeChanged);
        var body = mirror.Templates[0];
        Assert.Equal((A, "Body", true, 0), (body.UniqueId, body.Name, body.IsWriteProtected, body.Index));
        Assert.Equal(("Me/Body", "Me"), (body.CplusPath, body.CplusFolder));
        Assert.Equal(new Vector3(1.2f, 1, 1), body.Bones["j_mune_l"].Scaling);
        Assert.Equal((B, 1), (mirror.Templates[1].UniqueId, mirror.Templates[1].Index));
        Assert.Same(body, mirror.Get(A));
    }

    [Fact]
    public void ApplyAll_WithReload_ReportsOnlyReloadedAll()
    {
        var mirror = new TemplateMirror();

        var result = mirror.ApplyAll([Data(A, "Body"), Data(B, "Face")], reload: true);

        Assert.Equal(new[] { Type.ReloadedAll }, Types(result));
        Assert.True(result.TreeChanged);
        Assert.Equal(2, mirror.Templates.Count);
    }

    [Fact]
    public void ApplyAll_KeepsTheSameObjectsAndBones_AndReportsWhatChanged()
    {
        var mirror = new TemplateMirror();
        mirror.ApplyAll([Data(A, "Body", "", false, ("j_mune_l", 1.2f), ("j_kosi", 1.1f))]);
        var body = mirror.Get(A)!;
        var breast = body.Bones["j_mune_l"];

        var result = mirror.ApplyAll([Data(A, "Torso", "", true, ("j_mune_l", 1.3f), ("j_asi_a_l", 0.9f))]);

        Assert.Same(body, mirror.Get(A));
        Assert.Same(breast, body.Bones["j_mune_l"]); //updated in place
        Assert.Equal(new Vector3(1.3f, 1, 1), breast.Scaling);
        Assert.Equal(new[] { "j_asi_a_l", "j_mune_l" }, body.Bones.Keys.Order());
        Assert.Equal(new[] { Type.Renamed, Type.WriteProtection, Type.DeletedBone, Type.UpdatedBone, Type.NewBone }, Types(result));
        Assert.Equal("Body", result.Events[0].Data);
        Assert.Equal(true, result.Events[1].Data);
        Assert.Equal(new[] { "j_kosi", "j_mune_l", "j_asi_a_l" }, result.Events.Skip(2).Select(e => (string)e.Data!).ToArray());
        Assert.True(result.TreeChanged); //the name is the tree name
    }

    [Fact]
    public void ApplyAll_UnchangedData_ReportsNothing()
    {
        var mirror = new TemplateMirror();
        mirror.ApplyAll([Data(A, "Body", "Me", false, ("j_mune_l", 1.2f))]);

        var result = mirror.ApplyAll([Data(A, "Body", "Me", false, ("j_mune_l", 1.2f))]);

        Assert.Empty(result.Events);
        Assert.False(result.TreeChanged);
    }

    [Fact]
    public void ApplyAll_DropsTemplatesCustomizePlusNoLongerHas_AndReindexes()
    {
        var mirror = new TemplateMirror();
        mirror.ApplyAll([Data(A, "Body"), Data(B, "Face")]);
        var body = mirror.Get(A)!;
        var face = mirror.Get(B)!;

        var result = mirror.ApplyAll([Data(B, "Face")]);

        var deleted = Assert.Single(result.Events);
        Assert.Equal((Type.Deleted, body), (deleted.Type, deleted.Template));
        Assert.Null(mirror.Get(A));
        Assert.False(mirror.Contains(body));
        Assert.Equal(0, face.Index);
        Assert.True(result.TreeChanged);
    }

    [Fact]
    public void MovingInTheTree_IsATreeChangeWithoutEvents()
    {
        var mirror = new TemplateMirror();
        mirror.Apply(Data(A, "Body", "Old"));

        var result = mirror.Apply(Data(A, "Body", "New/Folder"));

        Assert.Empty(result.Events);
        Assert.True(result.TreeChanged);
        Assert.Equal(("New/Folder/Body", "New/Folder"), (mirror.Get(A)!.CplusPath, mirror.Get(A)!.CplusFolder));
    }

    [Fact]
    public void Apply_AddsAtTheEnd_AndRemoveReportsDeleted()
    {
        var mirror = new TemplateMirror();
        mirror.Apply(Data(A, "Body"));

        var added = mirror.Apply(Data(B, "Face"));
        var face = mirror.Get(B)!;
        var removed = mirror.Remove(A);
        var again = mirror.Remove(A);

        Assert.Equal(new[] { Type.Created }, Types(added));
        Assert.Equal(new[] { Type.Deleted }, Types(removed));
        Assert.Empty(again.Events);
        Assert.False(again.TreeChanged);
        Assert.Equal(0, face.Index);
        Assert.Same(face, Assert.Single(mirror.Templates));
    }

    [Fact]
    public void Contains_IsTrueOnlyForTheMirroredObjectItself()
    {
        var mirror = new TemplateMirror();
        mirror.Apply(Data(A, "Body"));
        var copy = TemplateMirror.Create(Data(A, "Body"));

        Assert.True(mirror.Contains(mirror.Get(A)!));
        Assert.False(mirror.Contains(copy)); //same id, a different object (an editor copy, a temporary profile's template)
    }

    [Fact]
    public void Update_TakesTheBoneValuesAsCustomizePlusHasThem()
    {
        var data = new CplusBoneData(new Vector3(0.01f, 0, 0), new Vector3(0, 10, 0), new Vector3(1.25f, 1, 1), new Vector3(1, 1.1f, 1),
            true, false, true, true);
        var template = TemplateMirror.Create(new CplusTemplateData(A, "T", new Dictionary<string, CplusBoneData> { ["j_mune_l"] = data },
            false, 2, Date, Date, "T", ""));

        Assert.Equal(data, CplusConvert.ToData(template.Bones["j_mune_l"]));
        Assert.Equal(DataSource.PoseImport, template.Source);
    }
}
