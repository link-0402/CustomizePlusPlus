using System.Numerics;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> The unsaved edits held after Customize+ ended a session from outside: only what the session changed, per template. </summary>
public class HeldEditsTests
{
    private const string Breast = "j_mune_l";
    private const string Leg = "j_asi_a_l";
    private const string Waist = "j_kosi";
    private const string Head = "j_kao";
    private static readonly Guid Body = new("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid Face = new("00000000-0000-0000-0000-0000000000c2");

    private static BoneTransform Scaled(float x)
        => new() { Scaling = new Vector3(x, 1, 1) };

    private static Dictionary<string, BoneTransform> Bones(params (string Name, BoneTransform Bone)[] bones)
        => bones.ToDictionary(b => b.Name, b => b.Bone);

    [Fact]
    public void Of_HoldsOnlyWhatTheSessionChanged_RemovedBonesIncluded()
    {
        var baseline = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f)), (Waist, Scaled(1.1f)));
        var working = Bones((Breast, Scaled(1.4f)), (Waist, Scaled(1.1f)), (Head, Scaled(1.05f)), (Leg, new BoneTransform()));

        var held = HeldEdits.Of(Body, "Body", baseline, working, null, "closed")!;

        Assert.Equal(new[] { Breast, Head, Leg }.Order(), held.Changes.Keys.Order());
        Assert.Equal(1.4f, held.Changes[Breast]!.Scaling.X);
        Assert.Equal(1.05f, held.Changes[Head]!.Scaling.X);
        Assert.Null(held.Changes[Leg]); //edited back to nothing: taken out
        Assert.Equal((Body, "Body", "closed"), (held.TemplateId, held.TemplateName, held.Reason));
    }

    [Fact]
    public void Of_HoldsNothing_WithoutChanges_OrWhenCustomizePlusSavedTheWorkingCopy()
    {
        var baseline = Bones((Breast, Scaled(1.2f)));
        var working = Bones((Breast, Scaled(1.4f)));

        Assert.Null(HeldEdits.Of(Body, "Body", baseline, Bones((Breast, Scaled(1.2f))), null, "closed"));
        //its own window saved our edits before closing
        Assert.Null(HeldEdits.Of(Body, "Body", baseline, working, Bones((Breast, Scaled(1.4f))), "closed"));
        Assert.NotNull(HeldEdits.Of(Body, "Body", baseline, working, Bones((Breast, Scaled(1.2f))), "closed"));
    }

    [Fact]
    public void ApplyTo_PutsTheChangesOnTopOfTheTemplateAsItIsNow()
    {
        var baseline = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f)));
        var working = Bones((Breast, Scaled(1.4f)));
        var held = HeldEdits.Of(Body, "Body", baseline, working, null, "closed")!;

        //saved meanwhile in Customize+'s own window: the waist, and the leg changed again
        var current = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.8f)), (Waist, Scaled(1.1f)));
        var resumed = held.ApplyTo(current);

        Assert.Equal(new[] { Breast, Waist }.Order(), resumed.Keys.Order());
        Assert.Equal(1.4f, resumed[Breast].Scaling.X);
        Assert.Equal(1.1f, resumed[Waist].Scaling.X);
        Assert.NotSame(current[Waist], resumed[Waist]);
        Assert.Equal(0.8f, current[Leg].Scaling.X); //the template itself is left as it is
    }

    [Fact]
    public void TheHeldEdits_AreACopy_TheEditorGoesOnWithItsOwn()
    {
        var bone = Scaled(1.3f);
        var working = Bones((Breast, bone));
        var held = HeldEdits.Of(Body, "Body", Bones(), working, null, "closed")!;

        bone.Scaling = Vector3.One;
        working.Clear();

        Assert.Equal(1.3f, Assert.Single(held.Changes).Value!.Scaling.X);
    }

    [Fact]
    public void TheStore_KeepsOnePerTemplate_ANewerHoldReplacingTheOlder()
    {
        var store = new HeldEditsStore();
        var first = HeldEdits.Of(Body, "Body", Bones(), Bones((Breast, Scaled(1.2f))), null, "closed")!;
        var newer = HeldEdits.Of(Body, "Body", Bones(), Bones((Leg, Scaled(0.9f))), null, "reloaded")!;
        var face = HeldEdits.Of(Face, "Face", Bones(), Bones((Head, Scaled(1.1f))), null, "closed")!;

        store.Hold(first);
        store.Hold(face);
        store.Hold(newer);

        Assert.Equal(2, store.All.Count);
        Assert.Same(newer, store.Of(Body));
        Assert.Same(face, store.Of(Face));

        //resumed, discarded or saved: that template's alone go
        Assert.True(store.Remove(Body));
        Assert.Null(store.Of(Body));
        Assert.Same(face, Assert.Single(store.All));
        Assert.False(store.Remove(Body));
    }
}
