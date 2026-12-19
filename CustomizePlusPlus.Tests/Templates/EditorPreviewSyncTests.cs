using System.Globalization;
using System.Numerics;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> What our editor sends Customize+'s editor (the preview): only bones that differ, removals as default transforms. </summary>
public class EditorPreviewSyncTests
{
    private const string Breast = "j_mune_l";
    private const string Leg = "j_asi_a_l";
    private const string Root = "n_root";

    private static BoneTransform Scaled(float x)
        => new() { Scaling = new Vector3(x, 1, 1) };

    private static Dictionary<string, BoneTransform> Bones(params (string Name, BoneTransform Bone)[] bones)
        => bones.ToDictionary(b => b.Name, b => b.Bone);

    /// <summary> Records what was sent, as "bone=scaleX" or "bone=default". </summary>
    private static (List<string> Sent, Func<string, BoneTransform, bool?> Send) Recorder(Func<string, bool?>? accept = null)
    {
        var sent = new List<string>();
        return (sent, (bone, transform) =>
        {
            sent.Add($"{bone}={(transform.IsEdited(true) ? transform.Scaling.X.ToString("0.##", CultureInfo.InvariantCulture) : "default")}");
            return accept != null ? accept(bone) : true;
        });
    }

    [Fact]
    public void AfterReset_TheUnchangedTemplateSendsNothing()
    {
        var sync = new EditorPreviewSync();
        var saved = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f)));
        sync.Reset(saved);
        var (sent, send) = Recorder();

        Assert.Equal(0, sync.Push(Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f))), send));
        Assert.Empty(sent);
    }

    [Fact]
    public void OnlyTheChangedBoneIsSent_AndOnlyOncePerValue()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f))));
        var working = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f)));
        var (sent, send) = Recorder();

        working[Breast].Scaling = new Vector3(1.3f, 1, 1); //a drag frame changes the bone in place
        sync.Push(working, send);
        sync.Push(working, send); //the next frame without an edit
        working[Breast].Scaling = new Vector3(1.4f, 1, 1);
        sync.Push(working, send);

        Assert.Equal(new[] { $"{Breast}=1.3", $"{Breast}=1.4" }, sent);
    }

    [Fact]
    public void TheSentCopyIsNotTheWorkingObject()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(null);
        var working = Bones((Breast, Scaled(1.2f)));
        sync.Push(working, Recorder().Send);

        working[Breast].Scaling = new Vector3(1.5f, 1, 1);

        Assert.Equal(1.2f, sync.Sent[Breast].Scaling.X);
        Assert.Single(sync.Plan(working));
    }

    [Fact]
    public void ABoneResetToDefault_IsSentAsDefault_WhichCustomizePlusRemoves()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(Bones((Breast, Scaled(1.2f))));
        var working = Bones((Breast, Scaled(1.2f)));
        var (sent, send) = Recorder();

        working[Breast].Scaling = Vector3.One; //a reset keeps the bone in the working copy, at defaults
        sync.Push(working, send);
        sync.Push(working, send);

        Assert.Equal(new[] { $"{Breast}=default" }, sent);
        Assert.Empty(sync.Sent);
    }

    [Fact]
    public void ABoneLeavingTheWorkingCopy_IsSentAsDefault()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.9f))));
        var (sent, send) = Recorder();

        sync.Push(Bones((Leg, Scaled(0.9f))), send);

        Assert.Equal(new[] { $"{Breast}=default" }, sent);
        Assert.Equal(new[] { Leg }, sync.Sent.Keys);
    }

    [Fact]
    public void ADefaultBoneCustomizePlusDoesNotHave_IsNotSent()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(null);

        Assert.Empty(sync.Plan(Bones((Breast, new BoneTransform()))));
    }

    [Fact]
    public void PropagationAloneCountsAsAnEdit_AsInCustomizePlus()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(null);
        var (sent, send) = Recorder();

        sync.Push(Bones((Breast, new BoneTransform { PropagateScale = true })), send);

        Assert.Single(sent);
        Assert.True(sync.Sent.ContainsKey(Breast));
    }

    [Fact]
    public void TheRootBoneGoesLikeAnyOther()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(null);
        var root = new BoneTransform { Translation = new Vector3(0, 0.1f, 0) };

        var plan = sync.Plan(Bones((Root, root)));

        Assert.Equal(Root, Assert.Single(plan).Bone);
        Assert.Same(root, plan[0].Transform);
    }

    [Fact]
    public void UndoAndRedo_SendTheBonesTheyChangeBack()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(Bones((Breast, Scaled(1.2f))));
        var (sent, send) = Recorder();
        var before = Bones((Breast, Scaled(1.2f)));
        var after = Bones((Breast, Scaled(1.5f)), (Leg, Scaled(0.8f)));

        sync.Push(after, send);  //the edit
        sync.Push(before, send); //undo
        sync.Push(after, send);  //redo

        Assert.Equal(new[]
        {
            $"{Breast}=1.5", $"{Leg}=0.8",
            $"{Breast}=1.2", $"{Leg}=default",
            $"{Breast}=1.5", $"{Leg}=0.8",
        }, sent);
    }

    [Fact]
    public void ARefusedBone_IsSentAgain_SoTheSaveDiffCatchesUp()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(null);
        var refuse = true;
        var (sent, send) = Recorder(bone => bone != Leg || !refuse);
        var working = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.8f)));

        Assert.Equal(1, sync.Push(working, send));
        refuse = false;
        Assert.Equal(1, sync.Push(working, send)); //the full diff before a save

        Assert.Equal(new[] { $"{Breast}=1.2", $"{Leg}=0.8", $"{Leg}=0.8" }, sent);
        Assert.Empty(sync.Plan(working));
    }

    [Fact]
    public void ARefusedRemoval_IsNotRetried_CustomizePlusDidNotHaveTheBone()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(Bones((Breast, Scaled(1.2f))));
        var (sent, send) = Recorder(_ => false);

        sync.Push(Bones(), send);
        sync.Push(Bones(), send);

        Assert.Single(sent);
        Assert.Empty(sync.Sent);
    }

    [Fact]
    public void AFailedSend_ChangesNothing_RemovalsIncluded_AndIsSentAgain()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(Bones((Breast, Scaled(1.2f))));
        var fail = true;
        var (sent, send) = Recorder(_ => fail ? null : true);
        var working = Bones((Leg, Scaled(0.8f))); //drops the breast, adds the leg

        Assert.Equal(0, sync.Push(working, send));
        Assert.Equal(new[] { Breast }, sync.Sent.Keys); //a throwing removal is no refusal: Customize+ may still have the bone
        fail = false;
        Assert.Equal(2, sync.Push(working, send));

        Assert.Equal(4, sent.Count);
        Assert.Equal(new[] { Leg }, sync.Sent.Keys);
    }

    [Fact]
    public void SameEdits_IgnoresBonesThatEditNothing_AndComparesEveryValue()
    {
        Assert.True(EditorPreviewSync.SameEdits(Bones((Breast, Scaled(1.2f)), (Leg, new BoneTransform())), Bones((Breast, Scaled(1.2f)))));
        Assert.False(EditorPreviewSync.SameEdits(Bones((Breast, Scaled(1.2f))), Bones((Breast, Scaled(1.3f)))));
        Assert.False(EditorPreviewSync.SameEdits(Bones((Breast, Scaled(1.2f))), Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.8f)))));
        Assert.False(EditorPreviewSync.SameEdits(Bones((Breast, Scaled(1.2f))), Bones()));
        Assert.True(EditorPreviewSync.SameEdits(Bones(), Bones((Root, new BoneTransform()))));
    }

    [Fact]
    public void EverySentValueMatchesTheWorkingBone()
    {
        var sync = new EditorPreviewSync();
        sync.Reset(null);
        var bone = new BoneTransform
        {
            Translation = new Vector3(0.01f, 0, 0), Rotation = new Vector3(0, 10, 0), Scaling = new Vector3(1.25f, 1, 1),
            ChildScaling = new Vector3(1, 1.1f, 1), PropagateRotation = true, ChildScalingIndependent = true,
        };
        BoneTransform? received = null;

        sync.Push(Bones((Breast, bone)), (_, transform) => (received = transform) != null);

        Assert.True(CplusConvert.SameBone(bone, received!));
        Assert.True(CplusConvert.SameBone(bone, sync.Sent[Breast]));
    }
}
