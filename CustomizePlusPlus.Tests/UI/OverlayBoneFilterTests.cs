using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Xunit;
using Family = CustomizePlusPlus.Core.Data.BoneData.BoneFamily;

namespace CustomizePlusPlus.Tests.UI;

public class OverlayBoneFilterTests
{
    [Theory]
    [InlineData(OverlayBoneFilterMode.Main)]
    [InlineData(OverlayBoneFilterMode.Area)]
    [InlineData(OverlayBoneFilterMode.SelectedOnly)]
    [InlineData(OverlayBoneFilterMode.All)]
    public void Shows_AlwaysKeepsTheSelectedBoneAndItsTwin(OverlayBoneFilterMode mode)
    {
        Assert.True(OverlayBoneFilter.Shows(mode, Family.Legs, "j_ex_h0101_ke_a", Family.Hair, "j_ex_h0101_ke_a", null));
        Assert.True(OverlayBoneFilter.Shows(mode, Family.Legs, "j_sk_f_a_r", Family.Skirt, "j_sk_f_a_l", "j_sk_f_a_r"));
    }

    [Fact]
    public void Shows_MainKeepsTheBodyChainAndDropsTheRest()
    {
        string[] bodyChain =
        {
            "n_hara", "j_kosi", "j_sebo_a", "j_sebo_b", "j_sebo_c", "j_kubi", "j_kao",
            "j_mune_l", "j_mune_r", "j_sako_l", "j_sako_r", "j_ude_a_l", "j_ude_a_r", "j_ude_b_l", "j_ude_b_r",
            "j_te_l", "j_te_r", "j_asi_a_l", "j_asi_a_r", "j_asi_b_l", "j_asi_b_r", "j_asi_c_l", "j_asi_c_r",
            "j_asi_d_l", "j_asi_d_r",
        };

        foreach (var name in bodyChain)
            Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Main, Family.Spine, name, Family.Unknown, null, null), name);

        foreach (var name in new[] { "j_ex_h0101_ke_a", "j_hito_a_l", "j_sk_f_a_l", "n_throw", "j_f_bero_01" })
            Assert.False(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Main, Family.Spine, name, Family.Unknown, null, null), name);
    }

    [Fact]
    public void Shows_AreaKeepsOnlyTheChosenFamily()
    {
        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Area, Family.Hands, "j_hito_a_l", Family.Hands, null, null));
        Assert.False(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Area, Family.Hands, "j_ude_a_l", Family.Arms, null, null));
        //area mode doesn't fall back to the main bones
        Assert.False(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Area, Family.Hands, "j_kao", Family.Spine, null, null));
    }

    [Fact]
    public void Shows_SelectedOnlyDropsEverythingElse()
    {
        Assert.False(OverlayBoneFilter.Shows(OverlayBoneFilterMode.SelectedOnly, Family.Spine, "j_kao", Family.Spine, "j_te_l", "j_te_r"));
        Assert.False(OverlayBoneFilter.Shows(OverlayBoneFilterMode.SelectedOnly, Family.Spine, "j_kao", Family.Spine, null, null));
    }

    [Fact]
    public void Shows_AllKeepsEverything()
    {
        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.All, Family.Spine, "j_ex_h0101_ke_a", Family.Hair, null, null));
        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.All, Family.Spine, "some_modded_bone", Family.Unknown, null, null));
    }

    [Fact]
    public void Shows_MainHidesAnOldFaceBoneWhenItsDawntrailCounterpartExists()
    {
        var skeleton = new HashSet<string> { "j_f_eye_l", "j_f_mab_l", "j_ago", "j_f_ago", "j_f_lip_l", "j_f_mayu_l", "j_f_mmayu_l" };

        bool Main(string name, string? selected = null, string? twin = null)
            => OverlayBoneFilter.Shows(OverlayBoneFilterMode.Main, Family.Spine, name, Family.Unknown, selected, twin, skeleton.Contains);

        Assert.False(Main("j_f_eye_l"));
        Assert.True(Main("j_f_mab_l"));
        Assert.False(Main("j_ago"));
        Assert.True(Main("j_f_ago"));
        //the outer brow is a bone of its own on Dawntrail faces too, so it stays next to the mid brow
        Assert.True(Main("j_f_mayu_l"));
        Assert.True(Main("j_f_mmayu_l"));
        //no j_f_uslip_l on this skeleton
        Assert.True(Main("j_f_lip_l"));
        //the selected bone and its twin stay
        Assert.True(Main("j_f_eye_l", "j_f_eye_l"));
        Assert.True(Main("j_ago", "j_f_mab_l", "j_ago"));
        //without the skeleton both generations show
        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Main, Family.Spine, "j_f_eye_l", Family.Unknown, null, null));
    }

    [Fact]
    public void Shows_OnlyMainHidesOldFaceBones()
    {
        var skeleton = new HashSet<string> { "j_f_eye_l", "j_f_mab_l", "j_ago", "j_f_ago" };

        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.All, Family.Spine, "j_f_eye_l", Family.Face, null, null, skeleton.Contains));
        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.Area, Family.Face, "j_ago", Family.Face, null, null, skeleton.Contains));
        Assert.True(OverlayBoneFilter.Shows(OverlayBoneFilterMode.SelectedOnly, Family.Face, "j_ago", Family.Face, "j_ago", null, skeleton.Contains));
    }

    [Fact]
    public void DawntrailFaceBones_PairMainBonesOfBothGenerations()
    {
        foreach (var (old, newer) in OverlayBoneFilter.DawntrailFaceBones)
        {
            Assert.Contains(old, OverlayBoneFilter.MainBones);
            Assert.Contains(newer, OverlayBoneFilter.MainBones);
            Assert.DoesNotContain(old, OverlayBoneFilter.DawntrailFaceBones.Values);
        }
    }

    [Fact]
    public void MainBones_AllExistInTheBoneTable()
    {
        var missing = OverlayBoneFilter.MainBones.Where(BoneData.IsNewBone).ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void NearestShownAncestor_SkipsCulledBones()
    {
        var parents = new Dictionary<string, string>
        {
            ["j_te_l"] = "n_hte_l",
            ["n_hte_l"] = "j_ude_b_l",
            ["j_ude_b_l"] = "j_ude_a_l",
            ["j_ude_a_l"] = "j_sako_l",
        };
        var shown = new HashSet<string> { "j_te_l", "j_ude_a_l", "j_sako_l" };

        Assert.Equal("j_ude_a_l", OverlayBoneFilter.NearestShownAncestor("j_te_l", ParentOf(parents), shown.Contains));
        Assert.Equal("j_sako_l", OverlayBoneFilter.NearestShownAncestor("j_ude_a_l", ParentOf(parents), shown.Contains));
    }

    [Fact]
    public void NearestShownAncestor_IsNullWithoutShownAncestor()
    {
        var parents = new Dictionary<string, string> { ["j_te_l"] = "n_hte_l", ["n_hte_l"] = "j_ude_b_l" };

        Assert.Null(OverlayBoneFilter.NearestShownAncestor("j_te_l", ParentOf(parents), _ => false));
        Assert.Null(OverlayBoneFilter.NearestShownAncestor("n_root", ParentOf(parents), _ => true));
    }

    [Fact]
    public void NearestShownAncestor_StopsOnCycles()
    {
        var parents = new Dictionary<string, string> { ["a"] = "b", ["b"] = "c", ["c"] = "a" };
        var steps = 0;

        var result = OverlayBoneFilter.NearestShownAncestor("a", name =>
        {
            ++steps;
            return parents[name];
        }, _ => false, maxDepth: 10);

        Assert.Null(result);
        Assert.InRange(steps, 1, 11);
    }

    [Fact]
    public void NearestShownAncestor_FindsAncestorAtTheDepthLimit()
    {
        var parents = Enumerable.Range(0, 5).ToDictionary(i => $"b{i}", i => $"b{i + 1}");

        Assert.Equal("b5", OverlayBoneFilter.NearestShownAncestor("b0", ParentOf(parents), name => name == "b5", maxDepth: 5));
        Assert.Null(OverlayBoneFilter.NearestShownAncestor("b0", ParentOf(parents), name => name == "b5", maxDepth: 4));
    }

    private static Func<string, string?> ParentOf(Dictionary<string, string> parents)
        => name => parents.TryGetValue(name, out var parent) ? parent : null;
}
