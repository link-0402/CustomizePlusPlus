using System.Numerics;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using Xunit;

namespace CustomizePlusPlus.Tests.Bridge;

/// <summary> When our editor may open Customize+'s, when Customize+'s ended under ours, and the editor calls while Customize+ isn't there. </summary>
public class CplusEditorTests
{
    private static readonly Guid Edited = new("00000000-0000-0000-0000-0000000000e1");
    private static readonly Guid Other = new("00000000-0000-0000-0000-0000000000e2");

    [Fact]
    public void StartRefusal_NamesTheFirstProblem()
    {
        var idle = new CplusEditorState(false, false, Guid.Empty);

        Assert.Equal("Customize+ is still loading.", CplusEditorRules.StartRefusal(false, "Customize+ is still loading.", idle, true, true));
        Assert.Equal("Customize+ is not running.", CplusEditorRules.StartRefusal(false, null, idle, true, true));
        Assert.Contains("own bone editor is open", CplusEditorRules.StartRefusal(true, null, new CplusEditorState(true, false, Other), true, true));
        Assert.Contains("own bone editor is open", CplusEditorRules.StartRefusal(true, null, new CplusEditorState(false, true, Guid.Empty), true, true));
        Assert.Contains("doesn't have this template", CplusEditorRules.StartRefusal(true, null, idle, false, true));
        Assert.Contains("No character", CplusEditorRules.StartRefusal(true, null, idle, true, false));
        Assert.Null(CplusEditorRules.StartRefusal(true, null, idle, true, true));
    }

    [Fact]
    public void EndedOutside_WhenCustomizePlusClosedOrSwitchedTemplate()
    {
        Assert.False(CplusEditorRules.EndedOutside(Edited, new CplusEditorState(true, false, Edited)));
        Assert.False(CplusEditorRules.EndedOutside(Edited, new CplusEditorState(true, true, Edited))); //paused is still ours
        Assert.True(CplusEditorRules.EndedOutside(Edited, new CplusEditorState(false, false, Guid.Empty)));
        Assert.True(CplusEditorRules.EndedOutside(Edited, new CplusEditorState(true, false, Other)));
        Assert.True(CplusEditorRules.EndedOutside(Edited, default)); //what a bridge that isn't ready reads
    }

    [Fact]
    public void WithoutCustomizePlus_TheEditorIsIdle_StartSaysWhy_AndEveryCallFails()
    {
        ICplusEditor editor = CplusBridge.ForLocator(new CplusLocator(() => [], null, () => false), action => action(), null);

        Assert.Equal(default(CplusEditorState), editor.ReadEditor()); //read as closed, not unknown
        Assert.False(editor.IsEditorCharacterFound);
        Assert.False(editor.EditorHasChanges);
        Assert.StartsWith("Customize+ is still loading", editor.StartRefusal(Edited));
        Assert.False(editor.OpenEditor(Edited));
        Assert.Null(editor.EditorCharacter());
        Assert.False(editor.PreviewOn(new object()));
        Assert.False(editor.PreviewOnPlayer());
        Assert.False(editor.PushEditorBone("j_mune_l", new BoneTransform { Scaling = new Vector3(1.2f, 1, 1) }, out var error));
        Assert.Null(error);
        Assert.Null(editor.ReadEditorBones());
        Assert.False(editor.SaveEditor(false));
        Assert.False(editor.StopEditor());
    }
}
