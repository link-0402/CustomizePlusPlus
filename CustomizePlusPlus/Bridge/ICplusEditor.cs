using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.Bridge;

/// <summary> What Customize+'s template editor is doing; all false and empty while the bridge isn't ready. </summary>
internal readonly record struct CplusEditorState(bool IsActive, bool IsPaused, Guid TemplateId);

/// <summary>
/// Customize+'s template editor, the preview sink of ours: it shows the edited template on the own character, above every
/// profile, and saves it. Implemented by <see cref="CplusBridge"/>; every call does nothing and fails while it isn't ready.
/// The protocol around it (start order, rollback, restoring the preview character) is <see cref="Templates.CplusEditorSession"/>'s.
/// </summary>
internal interface ICplusEditor
{
    /// <summary> Null when the read threw: Customize+'s editor is in an unknown state, not ended. Inactive while the bridge isn't ready. </summary>
    CplusEditorState? ReadEditor();

    /// <summary> Whether Customize+ finds its editor's preview character. </summary>
    bool IsEditorCharacterFound { get; }

    /// <summary> Whether Customize+'s editor took any bone since it started; it saves only then. </summary>
    bool EditorHasChanges { get; }

    /// <summary> Why Customize+'s editor can't open on the template now (bridge, its editor busy, template, no character), null if it can. </summary>
    string? StartRefusal(Guid template);

    /// <summary> Customize+'s EnableEditor on the template; false when it refused or failed. </summary>
    bool OpenEditor(Guid template);

    /// <summary> Customize+'s editor's preview character (its saved one while the editor is closed), null when none is valid. Opaque: only for <see cref="PreviewOn"/>. </summary>
    object? EditorCharacter();

    /// <summary> Customize+'s ChangeEditorCharacter; true when its editor now previews on <paramref name="character"/>, already did included. </summary>
    bool PreviewOn(object character);

    /// <summary> <see cref="PreviewOn"/> the own character; false while none is logged in. </summary>
    bool PreviewOnPlayer();

    /// <summary>
    /// Customize+'s editor ModifyBoneTransform: sets the bone, or removes it for a transform that edits nothing. Null when the call
    /// threw, with the exception in <paramref name="error"/>; not logged, the caller does.
    /// </summary>
    bool? PushEditorBone(string bone, BoneTransform transform, out Exception? error);

    /// <summary> The bones of Customize+'s editor copy, null when it has none or they couldn't be read. </summary>
    IReadOnlyDictionary<string, BoneTransform>? ReadEditorBones();

    /// <summary> Customize+'s SaveChangesAndDisableEditor: saves (as a copy) if it has changes, and closes. </summary>
    bool SaveEditor(bool asCopy);

    /// <summary> Customize+'s DisableEditor: closes without saving. </summary>
    bool StopEditor();
}

/// <summary> When our editor may start on Customize+'s, and when Customize+'s ended under it. </summary>
internal static class CplusEditorRules
{
    /// <summary> Why the editor can't start, null if it can. </summary>
    public static string? StartRefusal(bool ready, string? bridgeFailure, CplusEditorState cplusEditor, bool templateFound, bool playerFound)
    {
        if (!ready)
            return bridgeFailure ?? "Customize+ is not running.";
        if (cplusEditor.IsActive || cplusEditor.IsPaused)
            return "Customize+'s own bone editor is open. Close it in Customize+ first.";
        if (!templateFound)
            return "Customize+ doesn't have this template.";
        if (!playerFound)
            return "No character is logged in to preview the edit on.";

        return null;
    }

    /// <summary> Customize+'s editor closed or moved to another template (its own window, an unload) while ours edits <paramref name="editedTemplate"/>. </summary>
    public static bool EndedOutside(Guid editedTemplate, CplusEditorState cplusEditor)
        => !cplusEditor.IsActive || cplusEditor.TemplateId != editedTemplate;
}
