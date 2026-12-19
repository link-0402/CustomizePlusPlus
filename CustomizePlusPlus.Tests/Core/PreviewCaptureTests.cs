using System.Numerics;
using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.Havok.Common.Base.Math.QsTransform;
using Xunit;
using Step = CustomizePlusPlus.Armatures.Services.PreviewSkeletonRules.Step;

namespace CustomizePlusPlus.Tests.Core;

/// <summary> When the read-only preview skeleton is built, rebuilt or dropped, and what the render hook's pose capture lets through. </summary>
public unsafe class PreviewCaptureTests
{
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Long = PreviewSkeletonRules.KeepUnseen + TimeSpan.FromSeconds(1);

    [Fact]
    public void Decide_CreatesForANewOrDifferentRenderedPlayer()
    {
        Assert.Equal(Step.Create, PreviewSkeletonRules.Decide(false, true, false, false, false, TimeSpan.Zero));
        //logged in on another character, or the own character got a new identifier
        Assert.Equal(Step.Create, PreviewSkeletonRules.Decide(true, true, false, true, false, Short));
    }

    [Fact]
    public void Decide_RebuildsAnUnbuiltOrChangedSkeleton()
    {
        Assert.Equal(Step.Rebuild, PreviewSkeletonRules.Decide(true, true, true, false, false, Short));
        Assert.Equal(Step.Rebuild, PreviewSkeletonRules.Decide(true, true, true, true, true, Short));
        Assert.Equal(Step.None, PreviewSkeletonRules.Decide(true, true, true, true, false, Short));
    }

    [Fact]
    public void Decide_KeepsAnUnseenArmatureUntilItsTimeRunsOut()
    {
        Assert.Equal(Step.None, PreviewSkeletonRules.Decide(true, false, true, true, false, Short));
        Assert.Equal(Step.None, PreviewSkeletonRules.Decide(true, false, true, true, false, PreviewSkeletonRules.KeepUnseen));
        Assert.Equal(Step.Drop, PreviewSkeletonRules.Decide(true, false, true, true, false, Long));
        //nothing to drop, nothing to build while no character is rendered
        Assert.Equal(Step.None, PreviewSkeletonRules.Decide(false, false, false, false, false, Long));
    }

    [Fact]
    public void NeedsSkeletonCheck_OnlyForTheBuiltArmatureOfTheRenderedPlayer()
    {
        Assert.True(PreviewSkeletonRules.NeedsSkeletonCheck(true, true, true, true));
        Assert.False(PreviewSkeletonRules.NeedsSkeletonCheck(false, true, false, false));
        Assert.False(PreviewSkeletonRules.NeedsSkeletonCheck(true, false, true, true));
        Assert.False(PreviewSkeletonRules.NeedsSkeletonCheck(true, true, false, true));
        Assert.False(PreviewSkeletonRules.NeedsSkeletonCheck(true, true, true, false));
    }

    [Fact]
    public void CaptureGuard_ReportsTheFirstFailureOnceAndStopsCapturing()
    {
        var guard = new CaptureGuard();
        var runs = 0;
        var reports = new List<Exception>();

        guard.Run(() => runs++, reports.Add);
        Assert.Equal(1, runs);
        Assert.False(guard.IsDisabled);

        guard.Run(() => { runs++; throw new InvalidOperationException("bad read"); }, reports.Add);
        guard.Run(() => runs++, reports.Add);
        guard.Run(() => throw new InvalidOperationException("again"), reports.Add);

        Assert.True(guard.IsDisabled);
        Assert.Equal(2, runs);
        Assert.Equal("bad read", Assert.Single(reports).Message);
    }

    [Fact]
    public void IsTarget_OnlyTheWatchedDrawObject()
    {
        Assert.True(RenderedPoseSnapshot.IsTarget(0x1000, 0x1000));
        Assert.False(RenderedPoseSnapshot.IsTarget(0x2000, 0x1000));
        Assert.False(RenderedPoseSnapshot.IsTarget(0x1000, 0));
        Assert.False(RenderedPoseSnapshot.IsTarget(0, 0));
    }

    [Fact]
    public void Snapshot_IgnoresOtherDrawObjectsAndHasNothingBeforeACapture()
    {
        var snapshot = new RenderedPoseSnapshot();
        Assert.False(snapshot.HasTarget);

        //never dereferenced: neither is the target
        snapshot.CaptureIfTarget(null);
        snapshot.CaptureIfTarget((CharacterBase*)0x2000);

        snapshot.SetTarget(0x1000);
        Assert.True(snapshot.HasTarget);
        snapshot.CaptureIfTarget((CharacterBase*)0x2000);

        var poses = Array.Empty<hkQsTransformf[]>();
        var counts = Array.Empty<int>();
        Assert.False(snapshot.CopyFramePoses(0x1000, ref poses, ref counts, out var partials));
        Assert.Equal(0, partials);
        Assert.False(snapshot.CopyFramePoses(0x2000, ref poses, ref counts, out _));

        snapshot.SetTarget(0);
        Assert.False(snapshot.HasTarget);
    }

    [Fact]
    public void CapturePointReading_TellsWhetherTheRenderChangedTheBone()
    {
        var same = new CapturePointReading(Vector3.One, new Vector3(0, 1, 0), new Vector3(1.00001f, 1, 1), new Vector3(0, 1, 0));
        Assert.False(same.RenderChanged);

        var scaled = new CapturePointReading(new Vector3(1, 2, 0), Vector3.Zero, new Vector3(1.5f, 2, 0), new Vector3(0, 0.01f, 0));
        Assert.True(scaled.RenderChanged);
        Assert.Equal(1.5f, scaled.ScaleRatio.X);
        Assert.Equal(1f, scaled.ScaleRatio.Y);
        Assert.True(float.IsNaN(scaled.ScaleRatio.Z)); //nothing to divide by
        Assert.Equal(new Vector3(0, 0.01f, 0), scaled.TranslationDelta);

        var moved = new CapturePointReading(Vector3.One, Vector3.Zero, Vector3.One, new Vector3(0.001f, 0, 0));
        Assert.True(moved.RenderChanged);
    }

    [Fact]
    public void CapturePointReading_DescribesBothSidesNextToTheWorkingCopy()
    {
        var reading = new CapturePointReading(Vector3.One, Vector3.Zero, new Vector3(1.25f, 1, 1), Vector3.Zero);

        var line = reading.Describe("j_mune_l", new BoneTransform { Scaling = new Vector3(1.25f, 1, 1) });
        Assert.Contains("j_mune_l", line);
        Assert.Contains("s after/before (1.25, 1, 1)", line);
        Assert.Contains("working copy s (1.25, 1, 1) t (0, 0, 0)", line);
        Assert.Contains("the render changed the bone", line);

        //a bone the working copy doesn't edit shows its defaults
        Assert.Contains("working copy s (1, 1, 1)", reading.Describe("j_kosi", null));
    }

    [Fact]
    public void CapturePointProbe_ReadsOnlyInDebugModeWithTheEditorOnABone()
    {
        Assert.True(CapturePointProbe.ShouldArm(true, true, "j_mune_l"));
        Assert.False(CapturePointProbe.ShouldArm(false, true, "j_mune_l"));
        Assert.False(CapturePointProbe.ShouldArm(true, false, "j_mune_l"));
        Assert.False(CapturePointProbe.ShouldArm(true, true, null));
    }

    [Fact]
    public void GameTransformIndices_AreCheckedAgainstTheNativeCounts()
    {
        Assert.True(ModelBone.IsInRange(0, 1));
        Assert.True(ModelBone.IsInRange(2, 3));
        Assert.False(ModelBone.IsInRange(3, 3)); //a partial skeleton or bone the character lost since the armature was built
        Assert.False(ModelBone.IsInRange(-1, 3));
        Assert.False(ModelBone.IsInRange(0, 0));
    }
}
