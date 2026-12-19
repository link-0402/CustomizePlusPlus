using System.Numerics;
using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;
using Xunit;

namespace CustomizePlusPlus.Tests.Templates;

/// <summary> Our editor's protocol with Customize+'s (the preview): start and its rollback, frames, both saves, stop, the preview character. </summary>
public class CplusEditorSessionTests
{
    private const string Breast = "j_mune_l";
    private const string Leg = "j_asi_a_l";
    private static readonly Guid Edited = new("00000000-0000-0000-0000-0000000000e1");
    private static readonly Guid Other = new("00000000-0000-0000-0000-0000000000e2");

    private static BoneTransform Scaled(float x)
        => new() { Scaling = new Vector3(x, 1, 1) };

    private static Dictionary<string, BoneTransform> Bones(params (string Name, BoneTransform Bone)[] bones)
        => bones.ToDictionary(b => b.Name, b => b.Bone);

    /// <summary> Customize+'s editor as its TemplateEditorManager behaves, with switches for failures and a log of the calls. </summary>
    private sealed class FakeEditor : ICplusEditor
    {
        public readonly List<string> Calls = [];
        public readonly Dictionary<string, BoneTransform> Copy = new();
        public bool Active, ReadThrows, PreviewFails, OpenFails, HasChanges;
        public Guid Template;
        public object? Character = "saved";
        public string? Refusal;
        public Func<string, bool?>? Push;

        public CplusEditorState? ReadEditor()
            => ReadThrows ? null : new CplusEditorState(Active, false, Active ? Template : Guid.Empty);

        public bool IsEditorCharacterFound
            => Active;

        public bool EditorHasChanges
            => HasChanges;

        public string? StartRefusal(Guid template)
            => Refusal;

        public bool OpenEditor(Guid template)
        {
            Calls.Add("open");
            if (OpenFails)
                return false;

            (Active, Template) = (true, template);
            Character ??= "player"; //EnableEditor saves the own character when none is valid
            return true;
        }

        public object? EditorCharacter()
            => Character;

        public bool PreviewOn(object character)
        {
            Calls.Add($"preview {character}");
            if (!Active)
                return false;

            Character = character;
            return true;
        }

        public bool PreviewOnPlayer()
            => !PreviewFails && PreviewOn("player");

        public bool? PushEditorBone(string bone, BoneTransform transform, out Exception? error)
        {
            error = null;
            if (Push?.Invoke(bone) is not { } accepted)
            {
                if (Push != null)
                {
                    error = new InvalidOperationException("push");
                    return null;
                }

                accepted = true;
            }

            if (!accepted)
                return false;

            HasChanges = true;
            if (transform.IsEdited(true))
                Copy[bone] = new BoneTransform(transform);
            else
                return Copy.Remove(bone);
            return true;
        }

        public IReadOnlyDictionary<string, BoneTransform>? ReadEditorBones()
            => Active ? Copy : null;

        public bool SaveEditor(bool asCopy)
        {
            Calls.Add(asCopy ? "save copy" : "save");
            Active = false;
            return true;
        }

        public bool StopEditor()
        {
            Calls.Add("stop");
            var was = Active;
            Active = false;
            return was;
        }
    }

    private static (CplusEditorSession Session, FakeEditor Editor, List<string> Warnings) Started(params (string Name, BoneTransform Bone)[] bones)
    {
        var editor = new FakeEditor();
        foreach (var (name, bone) in bones)
            editor.Copy[name] = new BoneTransform(bone);
        var warnings = new List<string>();
        var session = new CplusEditorSession(editor, warnings.Add);
        Assert.Null(session.Start(Edited, Bones(bones)));
        return (session, editor, warnings);
    }

    [Fact]
    public void Start_OpensThenPreviewsOnTheOwnCharacter()
    {
        var (session, editor, _) = Started();

        Assert.True(session.IsActive);
        Assert.Equal(new[] { "open", "preview player" }, editor.Calls);
        Assert.Equal("player", editor.Character);
    }

    [Fact]
    public void Start_FailingAfterCustomizePlusOpened_ClosesItAndGivesBackItsCharacter()
    {
        var editor = new FakeEditor { PreviewFails = true };
        var session = new CplusEditorSession(editor, _ => { });

        Assert.Contains("could not preview", session.Start(Edited, Bones()));

        Assert.False(session.IsActive);
        Assert.False(editor.Active);
        Assert.Equal(new[] { "open", "preview saved", "stop" }, editor.Calls);
    }

    [Fact]
    public void Start_RefusedOrNotOpened_TouchesNothingElse()
    {
        var refused = new FakeEditor { Refusal = "Customize+'s own bone editor is open." };
        Assert.Equal(refused.Refusal, new CplusEditorSession(refused, _ => { }).Start(Edited, Bones()));
        Assert.Empty(refused.Calls);

        var unopened = new FakeEditor { OpenFails = true };
        Assert.NotNull(new CplusEditorSession(unopened, _ => { }).Start(Edited, Bones()));
        Assert.Equal(new[] { "open" }, unopened.Calls);
    }

    [Fact]
    public void Frame_EndedOutside_EndsOurs_ButAnUnreadableOneKeepsIt()
    {
        var (session, editor, _) = Started();

        editor.ReadThrows = true;
        Assert.Equal(EditorFrame.Unknown, session.Frame());
        Assert.True(session.IsActive);

        editor.ReadThrows = false;
        Assert.Equal(EditorFrame.Live, session.Frame());

        editor.Template = Other; //Customize+'s own window switched template
        Assert.Equal(EditorFrame.Ended, session.Frame());
        Assert.False(session.IsActive);
    }

    [Fact]
    public void Save_ThroughCustomizePlus_GivesBackTheCharacterBeforeItCloses()
    {
        var (session, editor, _) = Started((Breast, Scaled(1.2f)));
        var working = Bones((Breast, Scaled(1.4f)));
        session.Sync(working);

        Assert.Equal(EditorSave.Saved, session.Save(working, false, out var reason));

        Assert.Null(reason);
        Assert.False(session.IsActive);
        Assert.Equal(new[] { "open", "preview player", "preview saved", "save" }, editor.Calls);
        Assert.Equal(1.4f, editor.Copy[Breast].Scaling.X);
    }

    [Fact]
    public void Save_CustomizePlusTookNoBone_GoesThroughTheMirror_AndStopCloses()
    {
        var (session, editor, _) = Started((Breast, Scaled(1.2f)));
        var working = Bones((Breast, Scaled(1.2f)), (Leg, new BoneTransform())); //differs only by a bone that edits nothing

        Assert.Equal(EditorSave.ThroughMirror, session.Save(working, true, out _));
        Assert.True(session.IsActive);
        Assert.True(session.Stop());

        Assert.Equal(new[] { "open", "preview player", "preview saved", "stop" }, editor.Calls);
    }

    [Fact]
    public void Save_RefusedWhenCustomizePlusOwnWindowChangedBones()
    {
        var (session, editor, _) = Started((Breast, Scaled(1.2f)));
        var working = Bones((Breast, Scaled(1.4f)));
        session.Sync(working);

        editor.Copy[Leg] = Scaled(0.7f); //edited in Customize+'s window, never shown in ours

        Assert.Equal(EditorSave.Refused, session.Save(working, false, out var reason));
        Assert.Contains("Customize+'s own editor window", reason);
        Assert.True(session.IsActive);
        Assert.DoesNotContain("save", editor.Calls);
    }

    [Fact]
    public void Save_RefusedWhenABoneDidNotReachCustomizePlus()
    {
        var (session, editor, _) = Started();
        editor.Push = bone => bone == Leg ? false : true;
        var working = Bones((Breast, Scaled(1.2f)), (Leg, Scaled(0.8f)));

        Assert.Equal(EditorSave.Refused, session.Save(working, false, out var reason));
        Assert.Contains("did not take every bone", reason);
    }

    [Fact]
    public void Save_AfterCustomizePlusClosed_IsLost_AndUnreadable_IsRefused()
    {
        var (session, editor, _) = Started();
        editor.ReadThrows = true;
        Assert.Equal(EditorSave.Refused, session.Save(Bones(), false, out _));
        Assert.True(session.IsActive);

        editor.ReadThrows = false;
        editor.Active = false;
        Assert.Equal(EditorSave.Ended, session.Save(Bones(), false, out var reason));
        Assert.Contains("nothing was saved", reason);
        Assert.False(session.IsActive);
    }

    [Fact]
    public void Stop_OnDiscardOrUnload_GivesBackTheCharacterThenCloses_Once()
    {
        var (session, editor, _) = Started();

        Assert.True(session.Stop());
        Assert.True(session.Stop()); //an unload after a discard calls nothing

        Assert.Equal(new[] { "open", "preview player", "preview saved", "stop" }, editor.Calls);
        Assert.False(editor.Active);
        Assert.Equal("saved", editor.Character);
    }

    [Fact]
    public void Stop_WithoutASavedCharacterBefore_LeavesTheOwnOne()
    {
        var editor = new FakeEditor { Character = null };
        var session = new CplusEditorSession(editor, _ => { });
        Assert.Null(session.Start(Edited, Bones()));

        session.Stop();

        Assert.Equal(new[] { "open", "preview player", "stop" }, editor.Calls);
        Assert.Equal("player", editor.Character);
    }

    [Fact]
    public void Relogged_PreviewsOnTheNewCharacter_RetryingEachFrameUntilItIsKnown()
    {
        var (session, editor, _) = Started();
        editor.Calls.Clear();

        editor.PreviewFails = true;
        session.Relogged();
        session.Frame();
        editor.PreviewFails = false;
        session.Frame();
        session.Frame();

        Assert.Equal(new[] { "preview player" }, editor.Calls);
    }

    [Fact]
    public void AFailingPush_IsLoggedOncePerBone_AndRetried()
    {
        var (session, editor, warnings) = Started();
        var fail = true;
        editor.Push = _ => fail ? null : true;
        var working = Bones((Breast, Scaled(1.2f)));

        session.Sync(working);
        session.Sync(working);
        session.Sync(working);
        Assert.Single(warnings);

        fail = false;
        session.Sync(working);
        Assert.Equal(1.2f, editor.Copy[Breast].Scaling.X);
    }

    [Fact]
    public void ALiveRow_ShowsTheWorkingCopy_AndAOneFieldEditKeepsTheOthers()
    {
        var bone = new ModelBone(null!, Breast, 0, 1);
        var working = Bones((Breast, new BoneTransform
        {
            Translation = new Vector3(0.01f, 0, 0), Rotation = new Vector3(0, 10, 0), Scaling = new Vector3(1.25f, 1, 1), PropagateScale = true,
        }));

        var row = Assert.Single(BoneEditRow.FromSkeleton([bone], working));
        Assert.Same(working[Breast], row.Transform);

        //what the inspector does with a changed field: copy the row's transform, change one attribute
        var edit = new BoneTransform(row.Transform);
        edit.UpdateAttribute(BoneAttribute.Position, new Vector3(0.02f, 0, 0), false);

        Assert.Equal(new Vector3(0.02f, 0, 0), edit.Translation);
        Assert.Equal(new Vector3(0, 10, 0), edit.Rotation);
        Assert.Equal(new Vector3(1.25f, 1, 1), edit.Scaling);
        Assert.True(edit.PropagateScale);

        //a bone the working copy doesn't have shows at defaults
        Assert.False(BoneEditRow.FromSkeleton([new ModelBone(null!, Leg, 0, 2)], working).Single().Transform.IsEdited(true));
    }

    //the saved preview character is Customize+'s own ActorIdentifier: kept, it would keep an unloaded Customize+ in memory
    private static object? HeldCharacter(CplusEditorSession session)
        => typeof(CplusEditorSession).GetField("_previousCharacter", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(session);

    [Fact]
    public void Abandon_EndsWithoutACallToCustomizePlus_AndLetsGoOfItsCharacter()
    {
        var (session, editor, _) = Started();
        Assert.Equal("saved", HeldCharacter(session));
        editor.Calls.Clear();

        session.Abandon();

        Assert.False(session.IsActive);
        Assert.Null(HeldCharacter(session));
        Assert.True(session.Stop());
        Assert.Empty(editor.Calls);
    }

    [Fact]
    public void EveryEnd_LetsGoOfTheCustomizePlusCharacter()
    {
        var (closedOutside, editor, _) = Started();
        editor.Active = false;
        Assert.Equal(EditorFrame.Ended, closedOutside.Frame());
        Assert.Null(HeldCharacter(closedOutside));

        var (stopped, _, _) = Started();
        Assert.True(stopped.Stop());
        Assert.Null(HeldCharacter(stopped));

        var (saved, savedEditor, _) = Started();
        savedEditor.HasChanges = true;
        Assert.Equal(EditorSave.Saved, saved.Save(Bones(), false, out _));
        Assert.Null(HeldCharacter(saved));
    }

    [Fact]
    public void AnEndOutside_GivesBackTheCharacterAtTheNextSessionsEnd_InPlaceOfItsOwn()
    {
        var (session, editor, warnings) = Started();
        editor.Active = false; //Customize+'s own window closed its editor: its character can't change now
        Assert.Equal(EditorFrame.Ended, session.Frame());
        Assert.True(session.HasPendingRestore);
        Assert.Single(warnings);
        Assert.Equal("player", editor.Character);

        Assert.Null(session.Start(Edited, Bones())); //previews on the own character again, which is what Customize+ has now
        Assert.False(session.HasPendingRestore);
        editor.Calls.Clear();
        Assert.True(session.Stop());

        Assert.Equal(new[] { "preview saved", "stop" }, editor.Calls);
        Assert.Equal("saved", editor.Character);
        Assert.Single(warnings);
    }

    [Fact]
    public void APendingRestore_IsGivenBackByAFailedStartToo_AndDroppedWhenCustomizePlusIsBoundAgain()
    {
        var (session, editor, warnings) = Started();
        editor.Active = false;
        session.Frame();

        editor.PreviewFails = true; //this start fails after Customize+'s editor opened
        editor.Calls.Clear();
        Assert.NotNull(session.Start(Edited, Bones()));
        Assert.Equal(new[] { "open", "preview saved", "stop" }, editor.Calls);
        Assert.False(session.HasPendingRestore);

        var (closed, closedEditor, closedWarnings) = Started();
        closedEditor.Active = false;
        Assert.Equal(EditorSave.Ended, closed.Save(Bones(), false, out _));
        Assert.True(closed.HasPendingRestore);
        closed.Abandon();
        Assert.False(closed.HasPendingRestore);
        Assert.Equal(2, closedWarnings.Count); //the end outside, then the restore that can't happen any more
    }

    [Fact]
    public void APendingRestore_IsDropped_WhenTheUserPickedAnotherCharacterSince()
    {
        var (session, editor, warnings) = Started();
        editor.Active = false;
        session.Frame();
        Assert.True(session.HasPendingRestore);

        editor.Character = "other"; //chosen in Customize+'s own window after its editor closed
        Assert.Null(session.Start(Edited, Bones()));
        Assert.False(session.HasPendingRestore);
        editor.Calls.Clear();
        session.Stop();

        Assert.Equal(new[] { "preview other", "stop" }, editor.Calls); //their choice comes back, not ours from before
        Assert.Equal("other", editor.Character);
        Assert.Equal(2, warnings.Count);
    }
}
