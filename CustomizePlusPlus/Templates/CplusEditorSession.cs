using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.Templates;

/// <summary> What a frame found Customize+'s editor doing. </summary>
internal enum EditorFrame
{
    Live,
    Paused,

    /// <summary> It closed or moved to another template: ours ends without saving. </summary>
    Ended,

    /// <summary> It couldn't be read this frame: ours stays and reads again next frame. </summary>
    Unknown,
}

/// <summary> How a save went. </summary>
internal enum EditorSave
{
    /// <summary> Customize+'s editor saved and closed. </summary>
    Saved,

    /// <summary> Customize+'s editor took no bone (ours differs only by bones that edit nothing) and would close without saving: save through the mirror, then <see cref="CplusEditorSession.Stop"/>. </summary>
    ThroughMirror,

    /// <summary> Nothing saved, the editor stays open; the reason says why. </summary>
    Refused,

    /// <summary> Customize+'s editor had closed: nothing is left to save into. </summary>
    Ended,
}

/// <summary>
/// Our editor's side of Customize+'s, the preview: opens it on the own character, keeps it holding the working copy, saves or
/// closes it, and gives it back the preview character it had before. Every call goes through <see cref="ICplusEditor"/>, so
/// tests drive it without Dalamud.
/// </summary>
internal sealed class CplusEditorSession
{
    private readonly ICplusEditor _editor;
    private readonly Action<string> _warn;
    private readonly EditorPreviewSync _preview = new();
    private readonly HashSet<string> _pushFailuresLogged = new();
    private Guid _template;
    private object? _previousCharacter;
    private object? _setCharacter;
    private object? _pendingRestore;
    private object? _pendingSet;
    private bool _forwardPlayer;

    public CplusEditorSession(ICplusEditor editor, Action<string> warn)
    {
        _editor = editor;
        _warn = warn;
    }

    /// <summary> Whether Customize+'s editor is open for ours, as far as this knows. </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// Whether a session ended from outside before it could give Customize+'s editor back its preview character: given back when
    /// the next session ends, in place of that one's.
    /// </summary>
    internal bool HasPendingRestore
        => _pendingRestore != null;

    /// <summary> Customize+'s editor as last read. </summary>
    public CplusEditorState State { get; private set; }

    /// <summary> Whether Customize+ found its preview character, as last read. </summary>
    public bool CharacterFound { get; private set; }

    /// <summary> What Customize+'s editor holds, as far as this knows. </summary>
    internal IReadOnlyDictionary<string, BoneTransform> Sent
        => _preview.Sent;

    /// <summary>
    /// Open Customize+'s editor on <paramref name="template"/> (whose bones are <paramref name="bones"/>), previewed on the own
    /// character; null when it did, else why not. A failure after Customize+'s editor opened closes it again.
    /// </summary>
    public string? Start(Guid template, IReadOnlyDictionary<string, BoneTransform> bones)
    {
        if (IsActive)
            return "The editor is already open.";
        if (_editor.StartRefusal(template) is { } refusal)
            return refusal;

        //read before EnableEditor: it makes the own character Customize+'s saved preview character when that has none
        var previous = _editor.EditorCharacter();

        //the user picked another preview character in Customize+ since: that choice stays
        if (_pendingRestore != null && !Equals(previous, _pendingSet))
        {
            _warn("Customize+'s preview character changed since its editor closed outside the bone editor; it is kept, not given back.");
            DropPendingRestore();
        }

        //Customize+ only changes the character of an active editor, and previews on its saved character until then
        if (!_editor.OpenEditor(template))
            return "Customize+ did not open its editor.";

        string? failure;
        try
        {
            failure = !PreviewOnPlayer()
                ? "Customize+'s editor could not preview on your character."
                : _editor.ReadEditor() is { IsActive: true } opened && opened.TemplateId == template
                    ? null
                    : "Customize+'s editor did not open on this template.";
        }
        catch (Exception ex)
        {
            failure = $"Opening Customize+'s editor failed: {ex.Message}";
        }

        if (failure != null)
        {
            var restore = _pendingRestore ?? previous;
            if (restore != null && _editor.PreviewOn(restore))
                DropPendingRestore();
            _editor.StopEditor();
            return failure;
        }

        _template = template;
        //the character before a session that ended outside is the one to give back
        _previousCharacter = _pendingRestore ?? previous;
        DropPendingRestore();
        _forwardPlayer = false;
        _pushFailuresLogged.Clear();
        _preview.Reset(bones);
        State = _editor.ReadEditor() ?? new CplusEditorState(true, false, template);
        CharacterFound = _editor.IsEditorCharacterFound;
        IsActive = true;
        return null;
    }

    /// <summary> Read Customize+'s editor for this frame. An unreadable one keeps ours as it is, to be read again next frame. </summary>
    public EditorFrame Frame()
    {
        if (!IsActive)
            return EditorFrame.Ended;

        if (_editor.ReadEditor() is not { } state)
            return EditorFrame.Unknown;

        if (CplusEditorRules.EndedOutside(_template, state))
        {
            EndOutside();
            return EditorFrame.Ended;
        }

        State = state;
        if (state.IsPaused)
            return EditorFrame.Paused;

        //after a relog the own character may not be known on the login itself
        if (_forwardPlayer && PreviewOnPlayer())
            _forwardPlayer = false;

        CharacterFound = _editor.IsEditorCharacterFound;
        return EditorFrame.Live;
    }

    /// <summary> Send Customize+'s editor the bones <paramref name="working"/> changed since the last call. </summary>
    public void Sync(IReadOnlyDictionary<string, BoneTransform> working)
    {
        if (!IsActive)
            return;

        _preview.Push(working, (bone, transform) =>
        {
            var sent = _editor.PushEditorBone(bone, transform, out var error);
            //once per bone and session: a failing bone is sent again every frame
            if (sent == null && _pushFailuresLogged.Add(bone))
                _warn($"Previewing bone {bone} in Customize+'s editor failed, retrying every frame:\n{error}");
            return sent;
        });
    }

    /// <summary> The own character logged in again: Customize+'s editor stays open over a relog, so it previews on the new one. </summary>
    public void Relogged()
    {
        if (IsActive)
            _forwardPlayer = !PreviewOnPlayer();
    }

    /// <summary>
    /// Save <paramref name="working"/> through Customize+'s editor. It is refused when Customize+'s copy holds anything else than
    /// ours after the last sync: bones changed in Customize+'s own window, or a bone it didn't take.
    /// </summary>
    public EditorSave Save(IReadOnlyDictionary<string, BoneTransform> working, bool asCopy, out string? reason)
    {
        reason = null;
        if (!IsActive || _editor.ReadEditor() is not { } state)
        {
            reason = "Customize+'s editor could not be read. Try again.";
            return EditorSave.Refused;
        }

        if (CplusEditorRules.EndedOutside(_template, state))
        {
            EndOutside();
            reason = "Customize+'s editor closed before the save; nothing was saved.";
            return EditorSave.Ended;
        }

        Sync(working);
        if (_editor.ReadEditorBones() is not { } theirs)
        {
            reason = "Customize+'s editor copy could not be read. Try again.";
            return EditorSave.Refused;
        }

        if (!EditorPreviewSync.SameEdits(theirs, working))
        {
            reason = EditorPreviewSync.SameEdits(theirs, _preview.Sent)
                ? "Customize+ did not take every bone of the edit. Try again."
                : "Bones were changed in Customize+'s own editor window while this one was open. Undo them there, or discard here.";
            return EditorSave.Refused;
        }

        if (!_editor.EditorHasChanges)
            return EditorSave.ThroughMirror;

        //only an active editor changes its character, so before the save closes it
        RestoreCharacter();
        if (!_editor.SaveEditor(asCopy))
        {
            PreviewOnPlayer();
            reason = "Customize+ did not save the edited template.";
            return EditorSave.Refused;
        }

        End();
        return EditorSave.Saved;
    }

    /// <summary> Close Customize+'s editor without saving, giving back its preview character first. False when it didn't close. </summary>
    public bool Stop()
    {
        if (!IsActive)
            return true;

        RestoreCharacter();
        End();
        return _editor.StopEditor();
    }

    /// <summary>
    /// Customize+ went away or was bound again under us: ours ends without a call to it, and lets go of its preview character, so
    /// nothing here keeps an unloaded Customize+ from being collected.
    /// </summary>
    public void Abandon()
    {
        if (_pendingRestore != null)
            _warn("Customize+ was bound again before the bone editor gave back its editor's preview character; it keeps the own character.");
        DropPendingRestore();
        End();
    }

    //Customize+ only changes the character of an active editor, and its editor closed: the character is given back at the next end
    private void EndOutside()
    {
        if (_previousCharacter != null)
        {
            _pendingRestore = _previousCharacter;
            _pendingSet = _setCharacter;
            _warn("Customize+'s editor closed outside the bone editor, so its preview character could not be given back yet; that happens when the bone editor next ends.");
        }

        End();
    }

    //the previous character is Customize+'s own ActorIdentifier: held only while the session runs (and as the pending restore
    //until the next session ends or Customize+ is bound again)
    private void End()
    {
        IsActive = false;
        _previousCharacter = null;
        _setCharacter = null;
    }

    private void DropPendingRestore()
    {
        _pendingRestore = null;
        _pendingSet = null;
    }

    //and notes the character Customize+ previews on now, the one a pending restore is checked against
    private bool PreviewOnPlayer()
    {
        if (!_editor.PreviewOnPlayer())
            return false;

        _setCharacter = _editor.EditorCharacter();
        return true;
    }

    private void RestoreCharacter()
    {
        //no valid saved character before ours: Customize+'s EnableEditor saved the own character, which stays
        if (_previousCharacter != null && !_editor.PreviewOn(_previousCharacter))
            _warn("Customize+'s editor did not take back its preview character.");
    }
}
