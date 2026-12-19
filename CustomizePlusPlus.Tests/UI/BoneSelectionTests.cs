using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Xunit;

namespace CustomizePlusPlus.Tests.UI;

/// <summary> The click rules of the editor's bone selection, Instant Pose's <c>UiScenarios</c> selection checks. </summary>
public class BoneSelectionTests
{
    //j_kosi > j_sebo_a > (j_ude_a_l > j_te_l), (j_kao > j_f_a, j_f_b); j_kosi > j_asi_a_l
    private static readonly Dictionary<string, string> Parents = new()
    {
        ["j_sebo_a"] = "j_kosi",
        ["j_ude_a_l"] = "j_sebo_a",
        ["j_te_l"] = "j_ude_a_l",
        ["j_kao"] = "j_sebo_a",
        ["j_f_a"] = "j_kao",
        ["j_f_b"] = "j_kao",
        ["j_asi_a_l"] = "j_kosi",
    };

    private static readonly string[] All = ["j_kosi", "j_sebo_a", "j_ude_a_l", "j_te_l", "j_kao", "j_f_a", "j_f_b", "j_asi_a_l"];

    private static string? ParentOf(string bone)
        => Parents.GetValueOrDefault(bone);

    private static void Click(BoneSelection selection, string bone, bool ctrl, bool shift, IEnumerable<string>? shown = null)
        => BoneSelection.Click(selection, bone, ctrl, shift, shown ?? All, ParentOf);

    [Fact]
    public void Click_FollowsInstantPosesRules()
    {
        var selection = new BoneSelection();
        Click(selection, "j_ude_a_l", false, false);
        Click(selection, "j_asi_a_l", true, false);
        Assert.Equal(["j_ude_a_l", "j_asi_a_l"], selection.Bones);
        Assert.Equal("j_asi_a_l", selection.Primary);

        //Ctrl+click on a selected bone takes it out
        Click(selection, "j_asi_a_l", true, false);
        Assert.Equal(["j_ude_a_l"], selection.Bones);
        Assert.Equal("j_ude_a_l", selection.Primary);

        //Shift+click picks the bone with everything below it, in place of the selection
        Click(selection, "j_kao", false, true);
        Assert.Equal(["j_kao", "j_f_a", "j_f_b"], selection.Bones);
        Assert.Equal("j_kao", selection.Primary);

        //Ctrl+Shift+click adds the subtree
        Click(selection, "j_ude_a_l", true, true);
        Assert.Equal(5, selection.Count);
        Assert.Equal("j_ude_a_l", selection.Primary);

        //a plain click picks only that bone
        Click(selection, "j_kosi", false, false);
        Assert.Equal(["j_kosi"], selection.Bones);
        Assert.Equal("j_kosi", selection.Primary);
    }

    [Fact]
    public void CtrlClick_RemovingThePrimaryFallsBackToTheLastPicked()
    {
        var selection = new BoneSelection();
        Click(selection, "j_kao", false, false);
        Click(selection, "j_te_l", true, false);
        Click(selection, "j_asi_a_l", true, false);
        Click(selection, "j_kao", true, false);
        Click(selection, "j_kao", true, false);
        Assert.Equal("j_kao", selection.Primary);

        Click(selection, "j_kao", true, false);

        Assert.Equal(["j_te_l", "j_asi_a_l"], selection.Bones);
        Assert.Equal("j_asi_a_l", selection.Primary);
    }

    [Fact]
    public void CtrlClick_RemovingTheLastBoneLeavesNoPrimary()
    {
        var selection = new BoneSelection();
        Click(selection, "j_kao", false, false);
        Click(selection, "j_kao", true, false);

        Assert.Empty(selection.Bones);
        Assert.Null(selection.Primary);
    }

    [Fact]
    public void ShiftClick_OnlyPicksTheShownBonesBelowAndAlwaysTheClickedOne()
    {
        var selection = new BoneSelection();

        Click(selection, "j_kao", false, true, ["j_kosi", "j_f_a", "j_asi_a_l"]);

        Assert.Equal(["j_kao", "j_f_a"], selection.Bones);
        Assert.Equal("j_kao", selection.Primary);
    }

    [Fact]
    public void ShiftClick_FindsShownBonesBelowAHiddenOne()
    {
        var selection = new BoneSelection();

        Click(selection, "j_sebo_a", false, true, ["j_sebo_a", "j_te_l", "j_asi_a_l"]);

        Assert.Equal(["j_sebo_a", "j_te_l"], selection.Bones);
    }

    [Fact]
    public void CtrlShiftClick_KeepsTheSelectionAndMakesTheClickedBonePrimary()
    {
        var selection = new BoneSelection();
        Click(selection, "j_asi_a_l", false, false);

        Click(selection, "j_kao", true, true);

        Assert.Equal(["j_asi_a_l", "j_kao", "j_f_a", "j_f_b"], selection.Bones);
        Assert.Equal("j_kao", selection.Primary);
    }

    [Fact]
    public void Subtree_StopsOnAParentLoop()
    {
        string? Looped(string bone) => bone switch { "a" => "b", "b" => "a", _ => null };

        Assert.Equal(["c"], BoneSelection.Subtree("c", ["a", "b"], Looped));
    }

    [Fact]
    public void Keep_DropsMissingBonesAndPicksANewPrimary()
    {
        var selection = new BoneSelection();
        Click(selection, "j_kao", false, false);
        Click(selection, "j_te_l", true, false);
        Click(selection, "j_f_a", true, false);
        var version = selection.Version;

        selection.Keep(bone => bone != "j_f_a" && bone != "j_kao");

        Assert.Equal(["j_te_l"], selection.Bones);
        Assert.Equal("j_te_l", selection.Primary);
        Assert.NotEqual(version, selection.Version);
    }

    [Fact]
    public void Keep_LeavesTheVersionWhenEveryBoneExists()
    {
        var selection = new BoneSelection();
        Click(selection, "j_kao", false, false);
        Click(selection, "j_te_l", true, false);
        var version = selection.Version;

        selection.Keep(_ => true);

        Assert.Equal(["j_kao", "j_te_l"], selection.Bones);
        Assert.Equal("j_te_l", selection.Primary);
        Assert.Equal(version, selection.Version);
    }

    [Fact]
    public void Contains_FollowsEveryChange()
    {
        var selection = new BoneSelection();
        Click(selection, "j_kao", false, true);
        Assert.True(selection.Contains("j_f_b"));

        Click(selection, "j_f_b", true, false);
        Assert.False(selection.Contains("j_f_b"));

        Click(selection, "j_te_l", true, false);
        selection.Keep(bone => bone != "j_kao");
        Assert.False(selection.Contains("j_kao"));
        Assert.True(selection.Contains("j_te_l"));

        Click(selection, "j_kosi", false, false);
        Assert.False(selection.Contains("j_te_l"));
        Assert.True(selection.Contains("j_kosi"));

        selection.Clear();
        Assert.False(selection.Contains("j_kosi"));
    }

    [Fact]
    public void Version_OnlyGoesUpWhenTheSelectionChanges()
    {
        var selection = new BoneSelection();
        selection.Clear();
        Assert.Equal(0, selection.Version);

        selection.Only("j_kao");
        var version = selection.Version;
        selection.Only("j_kao");
        Assert.Equal(version, selection.Version);

        Click(selection, "j_kao", false, true, ["j_kosi"]);
        Assert.Equal(version, selection.Version);

        selection.Clear();
        Assert.NotEqual(version, selection.Version);
        Assert.Null(selection.Primary);
    }
}
