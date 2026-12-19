using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Enums;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;
using Dalamud.Plugin.Services;
using Penumbra.GameData.Actors;
using System.Collections.Immutable;

namespace CustomizePlusPlus.Templates;

public class TemplateEditorManager : IDisposable
{
    private readonly TemplateChanged _event;
    private readonly Logger _logger;
    private readonly GameObjectService _gameObjectService;
    private readonly TemplateManager _templateManager;
    private readonly IClientState _clientState;
    private readonly TemplateEditorHistory _history = new();
    private TemplateEditorSnapshot? _sessionBaseline;

    //per-bone edit logs of the session, and the bone states they were last brought up to date with
    private ImmutableDictionary<string, ImmutableList<BoneEditEntry>> _boneLogs = BoneEditLog.EmptyLogs;
    private Dictionary<string, BoneTransformState> _logBaseBones = new();

    /// <summary>
    /// Reference to the original template which is currently being edited, should not be edited!
    /// </summary>
    private Template _currentlyEditedTemplateOriginal;

    /// <summary>
    /// Internal profile for the editor
    /// </summary>
    public Profile EditorProfile { get; private set; }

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
    /// Is editor currently paused? Happens automatically when editor is not compatible with the current game state.
    /// Keeps editor state frozen and prevents any changes to it, also sets editor profile as disabled.
    /// </summary>
    public bool IsEditorPaused { get; private set; }

    /// <summary>
    /// Indicates if there are any changes in current editing session or not
    /// </summary>
    public bool HasChanges { get; private set; }

    public bool CanUndo => IsEditorActive && !IsEditorPaused && _history.CanUndo;

    public bool CanRedo => IsEditorActive && !IsEditorPaused && _history.CanRedo;

    /// <summary>
    /// Name of the preview character for the editor
    /// </summary>
    public ActorIdentifier Character => EditorProfile.Characters[0];

    /// <summary>
    /// Checks if preview character exists at the time of call
    /// </summary>
    public bool IsCharacterFound
    {
        get
        {
            var playerName = _gameObjectService.GetCurrentPlayerName();
            return _gameObjectService.FindActorsByIdentifierIgnoringOwnership(Character)
                .Where(x => x.Item1.Type != Penumbra.GameData.Enums.IdentifierType.Owned || x.Item1.IsOwnedByLocalPlayer())
                .Any();
        }
    }

    public bool IsKeepOnlyEditorProfileActive { get; set; } //todo

    public TemplateEditorManager(
        TemplateChanged @event,
        Logger logger,
        TemplateManager templateManager,
        GameObjectService gameObjectService,
        IClientState clientState)
    {
        _event = @event;
        _logger = logger;
        _templateManager = templateManager;
        _gameObjectService = gameObjectService;
        _clientState = clientState;

        _clientState.Login += OnLogin;

        EditorProfile = new Profile()
        {
            Templates = new List<Template>(),
            Enabled = false,
            Name = "Template editor profile",
            ProfileType = ProfileType.Editor,
        };

        //the preview character is always the own character, set on login and whenever the editor starts
        EditorProfile.Characters.Add(ActorIdentifier.Invalid);
    }

    public void Dispose()
    {
        _clientState.Login -= OnLogin;
    }

    /// <summary>
    /// Turn on editing of a specific template, previewed on the local player.
    /// </summary>
    internal bool EnableEditor(Template template)
    {
        if (IsEditorActive || IsEditorPaused)
            return false;

        CurrentlyEditedTemplateId = template.UniqueId;
        _currentlyEditedTemplateOriginal = template;
        CurrentlyEditedTemplate = new Template(template)
        {
            CreationDate = DateTimeOffset.UtcNow,
            ModifiedDate = DateTimeOffset.UtcNow,
            UniqueId = Guid.NewGuid(),
            Name = "Template editor temporary template"
        };

        //resolved every time: a plugin reload while logged in fires no Login event
        var localPlayer = _gameObjectService.GetCurrentPlayerActorIdentifier().CreatePermanent();
        if (localPlayer.IsValid && localPlayer != Character)
            ChangeEditorCharacterInternal(localPlayer); //will set EditorProfile.Character

        _logger.Debug($"Enabling editor profile for {template.Name} via character {Character.Incognito(null)}");

        EditorProfile.Templates.Clear(); //safeguard
        EditorProfile.Templates.Add(CurrentlyEditedTemplate);
        EditorProfile.Enabled = true;
        _history.Reset();
        ResetBoneLogs();
        _sessionBaseline = CaptureEditorState();
        HasChanges = false;
        IsEditorActive = true;

        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorEnabled, template, Character));

        return true;
    }

    /// <summary>
    /// Turn off editing of a specific template
    /// </summary>
    internal bool DisableEditor()
    {
        if (!IsEditorActive || IsEditorPaused)
            return false;

        _logger.Debug($"Disabling editor profile");

        //todo: can be optimized by storing actual reference to original template somewhere
        var template = _templateManager.GetTemplate(CurrentlyEditedTemplateId);
        var hasChanges = HasChanges;

        CurrentlyEditedTemplateId = Guid.Empty;
        CurrentlyEditedTemplate = null;
        _history.Reset();
        ResetBoneLogs();
        _sessionBaseline = null;
        EditorProfile.Enabled = false;
        EditorProfile.Templates.Clear();
        IsEditorActive = false;
        HasChanges = false;

        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorDisabled, template, (Character, hasChanges)));

        return true;
    }

    public void SaveChangesAndDisableEditor(bool asCopy = false)
    {
        if (!IsEditorActive || IsEditorPaused)
            return;

        if (!HasChanges)
        {
            DisableEditor();
            return;
        }

        var targetTemplate = _templateManager.GetTemplate(CurrentlyEditedTemplateId);
        if (targetTemplate == null)
            throw new Exception($"Fatal editor error: Template with ID {CurrentlyEditedTemplateId} not found in template manager");

        if (asCopy)
        {
            targetTemplate = _templateManager.Clone(targetTemplate, $"{targetTemplate.Name} - Copy {Guid.NewGuid().ToString().Substring(0, 4)}", false);
            HasChanges = false; //do this so EditorDisabled event sends proper info about the state of *currently edited* template
        }

        _templateManager.ApplyBoneChangesAndSave(targetTemplate, CurrentlyEditedTemplate!);

        DisableEditor();
    }

    private bool ChangeEditorCharacterInternal(ActorIdentifier character)
    {
        _logger.Debug($"Changing character name for editor profile from {EditorProfile.Characters.FirstOrDefault().Incognito(null)} to {character.Incognito(null)}");

        EditorProfile.Characters.Clear();
        EditorProfile.Characters.Add(character);

        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.EditorCharacterChanged, CurrentlyEditedTemplate, (character, EditorProfile)));

        return true;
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
        var localPlayer = _gameObjectService.GetCurrentPlayerActorIdentifier();
        if (!localPlayer.IsValid)
        {
            _logger.Warning("Can't retrieve local player on login");
            return;
        }

        localPlayer = localPlayer.CreatePermanent();

        if (Character != localPlayer)
        {
            _logger.Debug("Setting editor character to the logged in player");
            ChangeEditorCharacterInternal(localPlayer);
        }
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
