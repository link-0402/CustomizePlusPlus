using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;
using Dalamud.Plugin.Services;
using System.Collections.Immutable;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// The bone editor. It edits a working copy of the template (history, edit log, mirror mode, linked scale are all ours) and
/// uses Customize+'s own editor as the preview: Customize+ shows the edit on the own character, above every profile, gets
/// each frame the bones that changed, and saves. Our editor ends whenever Customize+'s does.
/// </summary>
public class TemplateEditorManager : IDisposable
{
    private readonly TemplateChanged _event;
    private readonly Logger _logger;
    private readonly TemplateManager _templateManager;
    private readonly IClientState _clientState;
    private readonly CplusBridge _bridge;
    private readonly ICplusEditor _cplusEditor;
    private readonly IFramework _framework;
    private readonly PreviewSkeleton _previewSkeleton;
    private readonly TemplateEditorHistory _history = new();
    private readonly CplusEditorSession _session;
    private TemplateEditorSnapshot? _sessionBaseline;

    //per-bone edit logs of the session, and the bone states they were last brought up to date with
    private ImmutableDictionary<string, ImmutableList<BoneEditEntry>> _boneLogs = BoneEditLog.EmptyLogs;
    private Dictionary<string, BoneTransformState> _logBaseBones = new();

    /// <summary>
    /// Reference to the original template which is currently being edited, should not be edited!
    /// </summary>
    private Template _currentlyEditedTemplateOriginal;

    /// <summary>
    /// The own character's read-only skeleton while the editor is active, for the overlay, map and bone list; null otherwise or
    /// before the character's skeleton was read. Bone values come from <see cref="CurrentlyEditedTemplate"/>, not from it.
    /// </summary>
    public Armature? PreviewArmature
        => IsEditorActive ? _previewSkeleton.Armature : null;

    /// <summary>
    /// Original ID of the template which is currently being edited
    /// </summary>
    public Guid CurrentlyEditedTemplateId { get; private set; }

    /// <summary>
    /// A copy of currently edited template, all changes must be done on this template
    /// </summary>
    public Template? CurrentlyEditedTemplate { get; private set; }

    public bool IsEditorActive { get; private set; }

    /// <summary>
    /// Is editor currently paused? Customize+'s editor is, when it is not compatible with the current game state.
    /// Keeps editor state frozen and prevents any changes to it.
    /// </summary>
    public bool IsEditorPaused
        => IsEditorActive && _session.State.IsPaused;

    /// <summary> Why the last start of the editor failed, null once it started. </summary>
    public string? LastStartFailure { get; private set; }

    /// <summary> Why the last save was refused or lost, null after one that worked. </summary>
    public string? LastSaveFailure { get; private set; }

    private readonly HeldEditsStore _held = new();

    /// <summary>
    /// The unsaved edits of the sessions Customize+ ended from outside, one per template, until <see cref="ResumeHeldEdits"/>,
    /// <see cref="DiscardHeldEdits"/> or a save on the template.
    /// </summary>
    public IReadOnlyCollection<HeldEdits> AllHeldEdits
        => _held.All;

    /// <summary> The held edits of <paramref name="templateId"/>, null if none. </summary>
    public HeldEdits? HeldEditsOf(Guid templateId)
        => _held.Of(templateId);

    /// <summary>
    /// Indicates if there are any changes in current editing session or not
    /// </summary>
    public bool HasChanges { get; private set; }

    public bool CanUndo => IsEditorActive && !IsEditorPaused && _history.CanUndo;

    public bool CanRedo => IsEditorActive && !IsEditorPaused && _history.CanRedo;

    /// <summary>
    /// Whether Customize+ finds its editor's preview character, as of the start of the frame
    /// </summary>
    public bool IsCharacterFound
        => IsEditorActive && _session.CharacterFound;

    public TemplateEditorManager(
        TemplateChanged @event,
        Logger logger,
        TemplateManager templateManager,
        IClientState clientState,
        CplusBridge bridge,
        IFramework framework,
        PreviewSkeleton previewSkeleton)
    {
        _previewSkeleton = previewSkeleton;
        _event = @event;
        _logger = logger;
        _templateManager = templateManager;
        _clientState = clientState;
        _bridge = bridge;
        _cplusEditor = bridge;
        _session = new CplusEditorSession(bridge, message => _logger.Warning(message));
        _framework = framework;

        _clientState.Login += OnLogin;
        _framework.Update += OnFrameworkUpdate;
        _bridge.StateChanged += OnBridgeStateChanged;
    }

    public void Dispose()
    {
        _clientState.Login -= OnLogin;
        _framework.Update -= OnFrameworkUpdate;
        _bridge.StateChanged -= OnBridgeStateChanged;

        //unloading Customize++ must not leave Customize+'s editor open; the bridge is disposed after this (it was created first)
        if (IsEditorActive && !_session.Stop())
            _logger.Warning("Customize+'s editor did not close on unload; it may still show the discarded edit.");
    }

    /// <summary>
    /// Why the editor can't start on <paramref name="template"/> now, null if it can (a missing character shows only on start).
    /// </summary>
    public string? StartRefusal(Template template)
        => IsEditorActive
            ? "The editor is already open."
            : CplusEditorRules.StartRefusal(_bridge.IsReady, _bridge.FailureReason, _cplusEditor.ReadEditor() ?? default,
                _templateManager.IsMirrored(template), true);

    /// <summary>
    /// Turn on editing of a specific template, previewed on the local player by Customize+'s editor.
    /// On failure <see cref="LastStartFailure"/> says why.
    /// </summary>
    internal bool EnableEditor(Template template)
    {
        if (IsEditorActive || IsEditorPaused)
            return false;

        LastStartFailure = StartRefusal(template) ?? _session.Start(template.UniqueId, template.Bones);
        if (LastStartFailure != null)
        {
            _logger.Warning($"Bone editor not started: {LastStartFailure}");
            return false;
        }

        try
        {
            LastSaveFailure = null;
            CurrentlyEditedTemplateId = template.UniqueId;
            _currentlyEditedTemplateOriginal = template;
            CurrentlyEditedTemplate = new Template(template)
            {
                CreationDate = DateTimeOffset.UtcNow,
                ModifiedDate = DateTimeOffset.UtcNow,
                UniqueId = Guid.NewGuid(),
                Name = "Template editor temporary template"
            };

            _logger.Debug($"Enabling the editor for {template.Name}, previewed on the own character by Customize+'s editor");

            _history.Reset();
            ResetBoneLogs();
            _sessionBaseline = CaptureEditorState();
            HasChanges = false;
            IsEditorActive = true;
        }
        catch (Exception ex)
        {
            //Customize+'s editor opened for ours: it must not stay open while ours isn't
            _logger.Error($"Starting the bone editor failed, closing Customize+'s editor again:\n{ex}");
            if (!_session.Stop())
                _logger.Warning("Customize+'s editor did not close; it may still show the template.");
            ClearSession();
            LastStartFailure = $"Starting the bone editor failed: {ex.Message}";
            return false;
        }

        //ours and Customize+'s are both open now: a failing handler leaves them so
        try
        {
            _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorEnabled, template, null));
        }
        catch (Exception ex)
        {
            _logger.Error($"A handler of the bone editor's start failed; the editor stays open:\n{ex}");
        }

        return true;
    }

    /// <summary>
    /// Start the editor on <paramref name="templateId"/> again and put its held changes on top of the template as it is now, as one
    /// undo step. On failure the edits stay held and <see cref="LastStartFailure"/> says why.
    /// </summary>
    public bool ResumeHeldEdits(Guid templateId)
    {
        if (_held.Of(templateId) is not { } held)
            return false;

        if (_templateManager.GetTemplate(held.TemplateId) is not { } template)
        {
            LastStartFailure = $"Customize+ no longer has template {held.TemplateName}.";
            return false;
        }

        if (!EnableEditor(template))
            return false;

        if (!CanModifyEditor())
        {
            //paused at once: the bones can't go back now
            if (!_session.Stop())
                _logger.Warning("Customize+'s editor did not close; it may still show the template.");
            EndEditor();
            LastStartFailure = "Customize+'s editor is paused. Try again.";
            return false;
        }

        ExecuteAtomicEdit(() =>
        {
            //the working copy is the template as it is now: changes saved since in Customize+'s own window stay under the held ones
            var working = CurrentlyEditedTemplate!;
            var resumed = held.ApplyTo(working.Bones);
            foreach (var boneName in working.Bones.Keys.Except(resumed.Keys).ToList())
                _templateManager.ModifyBoneTransform(working, boneName, new BoneTransform());

            foreach (var (boneName, transform) in resumed)
                _templateManager.ModifyBoneTransform(working, boneName, transform);
        });

        _held.Remove(templateId);
        _logger.Information($"Resumed the unsaved edits of {held.TemplateName}.");
        return true;
    }

    /// <summary> Let go of the held edits of <paramref name="templateId"/>. </summary>
    public void DiscardHeldEdits(Guid templateId)
    {
        if (_held.Of(templateId) is not { } held)
            return;

        _held.Remove(templateId);
        _logger.Information($"Discarded the unsaved edits of {held.TemplateName}.");
    }

    /// <summary>
    /// Turn off editing of a specific template, discarding the changes
    /// </summary>
    internal bool DisableEditor()
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        if (!_session.Stop())
            _logger.Warning("Customize+'s editor did not close; it may still show the discarded edit.");

        EndEditor();
        return true;
    }

    /// <summary>
    /// Ends our side of the editor, discarding the working copy, or holding what it changed (<see cref="HeldEditsOf"/>) when
    /// Customize+ ended the session (<paramref name="endedOutside"/> says how) with unsaved changes.
    /// </summary>
    private void EndEditor(string? endedOutside = null)
    {
        _logger.Debug($"Disabling editor profile");

        var hasChanges = HasChanges;
        if (endedOutside != null && hasChanges)
            HoldEdits(endedOutside);

        //todo: can be optimized by storing actual reference to original template somewhere
        var template = _templateManager.GetTemplate(CurrentlyEditedTemplateId);

        ClearSession();

        try
        {
            _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorDisabled, template, hasChanges));
        }
        catch (Exception ex)
        {
            _logger.Error($"A handler of the bone editor's end failed:\n{ex}");
        }
    }

    //what the session changed against its start; nothing when Customize+ has the working copy saved (a save in its own window)
    private void HoldEdits(string reason)
    {
        var id = CurrentlyEditedTemplateId;
        _templateManager.Refresh(id); //the save that closed Customize+'s editor may not have reached our list yet
        var saved = _templateManager.GetTemplate(id);
        var held = HeldEdits.Of(id, saved?.Name ?? _currentlyEditedTemplateOriginal.Name, _sessionBaseline?.CreateTransforms() ?? new(),
            CurrentlyEditedTemplate!.Bones, saved?.Bones, reason);
        if (held == null)
        {
            _logger.Information("Customize+ has the edited template as the bone editor had it; nothing to hold.");
            return;
        }

        _held.Hold(held);
        _logger.Information($"Holding the unsaved edits of {held.TemplateName} ({held.Changes.Count} bones): resume or discard them in the Templates tab.");
    }

    private void ClearSession()
    {
        CurrentlyEditedTemplateId = Guid.Empty;
        CurrentlyEditedTemplate = null;
        _history.Reset();
        ResetBoneLogs();
        _sessionBaseline = null;
        IsEditorActive = false;
        HasChanges = false;
    }

    /// <summary>
    /// Save through Customize+'s editor: it first gets every bone it doesn't have yet, so its copy is ours, then saves (as a copy)
    /// and closes. A save Customize+'s copy doesn't match ours is refused and the editor stays open.
    /// </summary>
    /// <returns> Whether the editor closed; <see cref="LastSaveFailure"/> says why a save was refused or lost. </returns>
    public bool SaveChangesAndDisableEditor(bool asCopy = false)
    {
        if (!IsEditorActive)
            return true;
        if (IsEditorPaused)
            return false;

        LastSaveFailure = null;
        if (!HasChanges)
            return DisableEditor();

        var editedId = CurrentlyEditedTemplateId;
        var targetTemplate = _templateManager.GetTemplate(editedId);
        if (targetTemplate == null)
            return RefuseSave($"Customize+ no longer has template {CurrentlyEditedTemplateId}.");

        switch (_session.Save(CurrentlyEditedTemplate!.Bones, asCopy, out var reason))
        {
            case EditorSave.Saved:
                //a save into the template itself makes its older held edits stale; a copy leaves them
                if (!asCopy)
                    _held.Remove(editedId);
                EndEditor();
                //Customize+ prunes bones that edit nothing as it saves, without an event; a copy's bones arrive after its creation event
                _templateManager.RefreshAll();
                return true;
            case EditorSave.Ended:
                _logger.Warning($"Bone editor save failed: {reason}");
                EndEditor(reason);
                LastSaveFailure = reason;
                return true;
            case EditorSave.Refused:
                return RefuseSave(reason!);
        }

        //Customize+ took no bone (ours differs only by bones that edit nothing) and would close without saving: save through the mirror
        if (asCopy)
        {
            targetTemplate = _templateManager.Clone(targetTemplate, $"{targetTemplate.Name} - Copy {Guid.NewGuid().ToString().Substring(0, 4)}", false);
            if (targetTemplate == null)
                return RefuseSave("Customize+ did not create the copy of the edited template.");

            HasChanges = false; //do this so EditorDisabled event sends proper info about the state of *currently edited* template
        }

        _templateManager.ApplyBoneChangesAndSave(targetTemplate, CurrentlyEditedTemplate!);
        if (!asCopy)
            _held.Remove(editedId);

        return DisableEditor();
    }

    private bool RefuseSave(string reason)
    {
        _logger.Warning($"Bone editor save refused: {reason}");
        LastSaveFailure = reason;
        return false;
    }

    /// <summary>
    /// Once a frame, before the UI draws: end ours if Customize+'s editor ended or moved to another template, else bring the
    /// preview up to date with the last frame's edits (all of them reach the game's next render either way). A frame Customize+'s
    /// editor can't be read in changes nothing.
    /// </summary>
    private void OnFrameworkUpdate(IFramework _)
    {
        if (!IsEditorActive)
            return;

        switch (_session.Frame())
        {
            case EditorFrame.Ended:
                _logger.Information("Customize+'s editor closed or switched template, closing the bone editor without saving.");
                EndEditor("Customize+'s editor closed or switched to another template.");
                break;
            case EditorFrame.Live:
                _session.Sync(CurrentlyEditedTemplate!.Bones);
                break;
        }
    }

    /// <summary>
    /// Customize+ went away or was bound again: its editor is not ours any more. Ours ends without saving, and the session lets go
    /// of what it held of Customize+ (its preview character), so an unloaded Customize+ can be collected.
    /// </summary>
    private void OnBridgeStateChanged()
    {
        //also when ours is closed: a preview character still to give back belongs to the Customize+ that went
        _session.Abandon();
        if (!IsEditorActive)
            return;

        _logger.Information($"Customize+ is {_bridge.State} now, closing the bone editor without saving.");
        EndEditor($"Customize+ was reloaded or stopped ({_bridge.State} now).");
    }

    /// <summary>
    /// Resets changes in currently edited template to default values
    /// </summary>
    public bool ResetBoneAttributeChanges(string boneName, BoneAttribute attribute)
        => EditWithLinkedScale(boneName, attribute, () => ResetBoneAttributeChangesCore(boneName, attribute));

    private bool ResetBoneAttributeChangesCore(string boneName, BoneAttribute attribute)
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        if (!CurrentlyEditedTemplate!.Bones.ContainsKey(boneName))
            return false;

        var resetValue = GetResetValueForAttribute(attribute);
        var defaultPropagationState = false;

        switch (attribute)
        {
            case BoneAttribute.Position:
                if ((resetValue == CurrentlyEditedTemplate!.Bones[boneName].Translation) &&
                    (defaultPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateTranslation))
                    return false;
                break;
            case BoneAttribute.Rotation:
                if ((resetValue == CurrentlyEditedTemplate!.Bones[boneName].Rotation) &&
                    (defaultPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateRotation))
                    return false;
                break;
            case BoneAttribute.Scale:
                if ((resetValue == CurrentlyEditedTemplate!.Bones[boneName].Scaling) &&
                    (defaultPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateScale) &&
                    (Vector3.One == CurrentlyEditedTemplate!.Bones[boneName].ChildScaling) &&
                    (false == CurrentlyEditedTemplate!.Bones[boneName].ChildScalingIndependent))
                    return false;
                break;
        }

        CurrentlyEditedTemplate!.Bones[boneName].UpdateAttribute(attribute, resetValue, defaultPropagationState);

        if (!HasChanges) //todo: safeguard, can be removed once/if this function itself is wrapped in historical edit calls
            HasChanges = true;

        return true;
    }

    /// <summary>
    /// Reverts changes in currently edited template to values set in saved copy of the template.
    /// Resets to default value if saved copy doesn't have that bone edited
    /// </summary>
    public bool RevertBoneAttributeChanges(string boneName, BoneAttribute attribute)
        => EditWithLinkedScale(boneName, attribute, () => RevertBoneAttributeChangesCore(boneName, attribute));

    private bool RevertBoneAttributeChangesCore(string boneName, BoneAttribute attribute)
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        //editing a bone back to default takes it out of the template; the saved copy may still have it
        if (!CurrentlyEditedTemplate!.Bones.ContainsKey(boneName))
            return _currentlyEditedTemplateOriginal.Bones.TryGetValue(boneName, out var saved) && saved != null
                && ModifyBoneTransform(boneName, saved.WithOnlyAttribute(attribute));

        Vector3? originalValue = null!;
        bool originalPropagationState = false;

        if (_currentlyEditedTemplateOriginal.Bones.ContainsKey(boneName))
        {
            switch (attribute)
            {
                case BoneAttribute.Position:
                    originalValue = _currentlyEditedTemplateOriginal.Bones[boneName].Translation;
                    originalPropagationState = _currentlyEditedTemplateOriginal.Bones[boneName].PropagateTranslation;
                    if ((originalValue == CurrentlyEditedTemplate!.Bones[boneName].Translation) &&
                        (originalPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateTranslation))
                        return false;
                    break;
                case BoneAttribute.Rotation:
                    originalValue = _currentlyEditedTemplateOriginal.Bones[boneName].Rotation;
                    originalPropagationState = _currentlyEditedTemplateOriginal.Bones[boneName].PropagateRotation;
                    if ((originalValue == CurrentlyEditedTemplate!.Bones[boneName].Rotation) &&
                        (originalPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateRotation))
                        return false;
                    break;
                case BoneAttribute.Scale:
                    originalValue = _currentlyEditedTemplateOriginal.Bones[boneName].Scaling;
                    originalPropagationState = _currentlyEditedTemplateOriginal.Bones[boneName].PropagateScale;
                    var originalChildScaling = _currentlyEditedTemplateOriginal.Bones[boneName].ChildScaling;
                    var originalChildScalingIndependent = _currentlyEditedTemplateOriginal.Bones[boneName].ChildScalingIndependent;
                    if ((originalValue == CurrentlyEditedTemplate!.Bones[boneName].Scaling) &&
                        (originalPropagationState == CurrentlyEditedTemplate!.Bones[boneName].PropagateScale) &&
                        (originalChildScaling == CurrentlyEditedTemplate!.Bones[boneName].ChildScaling) &&
                        (originalChildScalingIndependent == CurrentlyEditedTemplate!.Bones[boneName].ChildScalingIndependent))
                        return false;

                    CurrentlyEditedTemplate!.Bones[boneName].ChildScaling = originalChildScaling;
                    CurrentlyEditedTemplate!.Bones[boneName].ChildScalingIndependent = originalChildScalingIndependent;
                    break;
            }
        }
        else
        {
            originalValue = GetResetValueForAttribute(attribute);
            originalPropagationState = false;
        }

        CurrentlyEditedTemplate!.Bones[boneName].UpdateAttribute(attribute, originalValue.Value, originalPropagationState);

        if (!HasChanges) //todo: safeguard, can be removed once/if this function itself is wrapped in historical edit calls
            HasChanges = true;

        return true;
    }

    public bool ModifyBoneTransform(string boneName, BoneTransform transform)
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        if (!_templateManager.ModifyBoneTransform(CurrentlyEditedTemplate!, boneName, transform))
            return false;

        if (!HasChanges) //todo: safeguard, can be removed once/if this function itself is wrapped in historical edit calls
            HasChanges = true;

        return true;
    }

    /// <summary>
    /// Modifies a bone and, if a twin bone name is given, applies the mirrored transform to the twin as well.
    /// A changed scale also goes to the bones that follow theirs (<see cref="LinkedBoneScale"/>), unless <paramref name="linkScale"/> is
    /// false: point mode already spreads its edit over every bone weighted at the point, followers included.
    /// </summary>
    /// <param name="mirrorToTwin">
    /// The bone's <see cref="Armatures.Data.ModelBone.MirrorToTwin"/>, measured from the skeleton. Without it the twin gets the fixed reflection
    /// picked by the IVCS flag, which is wrong for some pairs.
    /// </param>
    /// <param name="linkTwinScale">
    /// Whether the twin's follower follows, <paramref name="linkScale"/> when null. An edit of several bones keeps a follower that has
    /// its own edit out (<see cref="UI.Windows.BoneGizmo.MultiBoneEdit.Plan"/>).
    /// </param>
    public void ModifyBoneTransformMirrored(string boneName, BoneTransform transform, string? twinBoneName, bool linkScale = true,
        Matrix4x4? mirrorToTwin = null, bool? linkTwinScale = null)
    {
        var before = CopyOfBone(boneName);
        var twinBefore = twinBoneName != null ? CopyOfBone(twinBoneName) : null;

        ModifyBoneTransform(boneName, transform);

        if (twinBoneName != null)
        {
            ModifyBoneTransform(
                twinBoneName,
                mirrorToTwin is { } mirror
                    ? TwinMirror.Reflect(transform, mirror)
                    : BoneData.IsIVCSCompatibleBone(boneName)
                        ? transform.GetSpecialReflection()
                        : transform.GetStandardReflection());
        }

        if (linkScale)
            SyncLinkedScale(boneName, before);
        if (twinBoneName != null && (linkTwinScale ?? linkScale))
            SyncLinkedScale(twinBoneName, twinBefore);
    }

    /// <summary> Runs a reset or revert of one bone attribute and, for the scale, carries the change over to the bone's follower. </summary>
    private bool EditWithLinkedScale(string boneName, BoneAttribute attribute, Func<bool> edit)
    {
        var before = CopyOfBone(boneName);
        if (!edit())
            return false;

        if (attribute == BoneAttribute.Scale)
            SyncLinkedScale(boneName, before);
        return true;
    }

    /// <summary> A copy of the bone's transform in the edited template, null if the template doesn't have it. </summary>
    private BoneTransform? CopyOfBone(string boneName)
        => CurrentlyEditedTemplate != null && CurrentlyEditedTemplate.Bones.TryGetValue(boneName, out var transform)
            ? transform?.DeepCopy()
            : null;

    /// <summary>
    /// After an edit of <paramref name="boneName"/>, gives its follower the new scale if the scale or its propagation changed.
    /// The follower is written even if the preview skeleton doesn't have it.
    /// </summary>
    private void SyncLinkedScale(string boneName, BoneTransform? before)
    {
        if (!CanModifyEditor() || LinkedBoneScale.FollowerOf(boneName) is not { } follower)
            return;

        var after = CopyOfBone(boneName);
        if (!LinkedBoneScale.ScaleStateChanged(before, after))
            return;

        ModifyBoneTransform(follower, LinkedBoneScale.FollowerTransform(after, CopyOfBone(follower)));
    }

    /// <summary>
    /// Occurs when user starts editing a bone value, should be called before any changes are made to it for undo/redo functionality.
    /// </summary>
    public void BeginEdit()
    {
        if (!CanModifyEditor())
            return;

        _history.BeginEdit(CaptureEditorState());
    }

    /// <summary>
    /// Occurs when user finishes editing a bone value, should be called after all changes are made to it for undo/redo functionality.
    /// </summary>
    public void EndEdit()
    {
        if (!CanModifyEditor())
            return;

        _history.EndEdit(CaptureEditorState());
        RefreshHasChanges();
    }

    /// <summary>
    /// Executes a single atomic edit, recording the state before and after the edit for undo/redo functionality.
    /// </summary>
    public void ExecuteAtomicEdit(Action edit)
    {
        if (!CanModifyEditor())
            return;

        var before = CaptureEditorState();
        edit();
        var after = CaptureEditorState();
        _history.RecordEdit(before, after);
        RefreshHasChanges(after);
    }

    public bool Undo()
    {
        if (!CanModifyEditor())
            return false;

        var current = CaptureEditorState();
        if (!_history.TryUndo(current, out var target))
            return false;

        RestoreEditorState(target);
        return true;
    }

    public bool Redo()
    {
        if (!CanModifyEditor())
            return false;

        var current = CaptureEditorState();
        if (!_history.TryRedo(current, out var target))
            return false;

        RestoreEditorState(target);
        return true;
    }

    /// <summary>
    /// Every edit made to a bone in this editing session, oldest first.
    /// </summary>
    internal IReadOnlyList<BoneEditEntry> GetBoneEditLog(string boneName)
        => _boneLogs.TryGetValue(boneName, out var log) ? log : ImmutableList<BoneEditEntry>.Empty;

    /// <summary>
    /// Removes one entry of a bone's edit log and reverts only what that edit changed on that bone; later edits stay.
    /// The removal is one undo step.
    /// </summary>
    internal bool RemoveBoneEditEntry(string boneName, int index)
    {
        if (!CanModifyEditor())
            return false;

        var before = CaptureEditorState();
        if (!_boneLogs.TryGetValue(boneName, out var log) || index < 0 || index >= log.Count)
            return false;

        var newLog = BoneEditLog.RemoveEntry(log, index, out var fieldsToWrite);
        var template = CurrentlyEditedTemplate!;
        var state = BoneEditLog.StateOf(CaptureBoneStates(template.Bones), boneName);
        foreach (var (field, value) in fieldsToWrite)
            state = BoneEditLog.Set(state, field, value);
        state = BoneEditLog.NormalizeChildScaling(state);

        //the log changes even when later edits won every field and the bone keeps its values
        var boneBefore = CopyOfBone(boneName);
        _templateManager.ModifyBoneTransform(template, boneName, state.CreateTransform());
        _boneLogs = newLog.IsEmpty ? _boneLogs.Remove(boneName) : _boneLogs.SetItem(boneName, newLog);

        //the intended state is the log's new base: the next sync doesn't log the removal, but does log what the template made of it
        //(a bone dropped below the edited threshold, a clamped value)
        _logBaseBones[boneName] = state;

        //the follower's change is logged as its own entry and lands in this undo step
        SyncLinkedScale(boneName, boneBefore);

        var after = CaptureEditorState();
        _history.RecordEdit(before, after);
        RefreshHasChanges(after);
        return true;
    }

    private bool CanModifyEditor()
        => IsEditorActive && !IsEditorPaused && CurrentlyEditedTemplate != null;

    /// <summary> Brings the bone edit logs up to date with the template first, so every snapshot's logs match its bones. </summary>
    private TemplateEditorSnapshot CaptureEditorState()
    {
        SyncBoneLogs();
        return TemplateEditorSnapshot.Capture(CurrentlyEditedTemplate!.Bones, _boneLogs);
    }

    /// <summary> Logs one entry per bone changed since the last sync. </summary>
    private void SyncBoneLogs()
    {
        var current = CaptureBoneStates(CurrentlyEditedTemplate!.Bones);
        _boneLogs = BoneEditLog.Sync(_boneLogs, _logBaseBones, current, DateTimeOffset.Now);
        _logBaseBones = current;
    }

    private void ResetBoneLogs()
    {
        _boneLogs = BoneEditLog.EmptyLogs;
        _logBaseBones = CurrentlyEditedTemplate != null ? CaptureBoneStates(CurrentlyEditedTemplate.Bones) : new();
    }

    private static Dictionary<string, BoneTransformState> CaptureBoneStates(IReadOnlyDictionary<string, BoneTransform> bones)
        => bones.ToDictionary(x => x.Key, x => BoneTransformState.Capture(x.Value));

    private void RestoreEditorState(TemplateEditorSnapshot snapshot)
    {
        var template = CurrentlyEditedTemplate!;
        foreach (var boneName in template.Bones.Keys.Except(snapshot.Bones.Keys).ToList())
            _templateManager.ModifyBoneTransform(template, boneName, new BoneTransform());

        foreach (var (boneName, transform) in snapshot.CreateTransforms())
            _templateManager.ModifyBoneTransform(template, boneName, transform);

        _boneLogs = snapshot.EditLogs;
        _logBaseBones = CaptureBoneStates(template.Bones);
        RefreshHasChanges(snapshot);
    }

    private void RefreshHasChanges(TemplateEditorSnapshot? current = null)
    {
        current ??= CaptureEditorState();
        HasChanges = _sessionBaseline != null && !_sessionBaseline.BonesEqual(current);
    }

    private void OnLogin()
    {
        //Customize+'s editor stays open over a relog, previewing on the character it had; retried each frame until the new one is known
        _session.Relogged();
    }

    private Vector3 GetResetValueForAttribute(BoneAttribute attribute)
    {
        switch (attribute)
        {
            case BoneAttribute.Scale:
                return Vector3.One;
            default:
                return Vector3.Zero;
        }
    }
}
