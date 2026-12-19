using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Events;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Enums;
using CustomizePlusPlus.Profiles.Events;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;
using Dalamud.Game.ClientState.Objects.Enums;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Enums;
using Penumbra.GameData.Interop;
using Penumbra.GameData.Structs;
using Penumbra.String;

namespace CustomizePlusPlus.Profiles;

/// <summary>
/// Customize+'s profiles, mirrored (<see cref="ProfileMirror"/>): the list and the default profiles are read through the
/// <see cref="CplusBridge"/> and kept current from Customize+'s events, and every change is made by Customize+ on its own profile,
/// which saves it. Customize++ stores no profiles of its own. While Customize+ isn't reachable the list is empty and changes do nothing.
/// </summary>
public class ProfileManager : IDisposable
{
    private readonly TemplateManager _templateManager;
    private readonly TemplateEditorManager _templateEditorManager;
    private readonly CplusBridge _bridge;
    private readonly Logger _logger;
    private readonly CplusSettings _cplusSettings;
    private readonly ActorManager _actorManager;
    private readonly GameObjectService _gameObjectService;
    private readonly ActorObjectManager _objectManager;
    private readonly ProfileChanged _event;
    private readonly TemplateChanged _templateChangedEvent;
    private readonly ReloadEvent _reloadEvent;
    private readonly ProfileMirror _mirror;

    public readonly List<Profile> Profiles = new();

    public Profile? DefaultProfile
        => _mirror.DefaultProfile;

    public Profile? DefaultLocalPlayerProfile
        => _mirror.DefaultLocalPlayerProfile;

    /// <summary> A profile appeared, went, or changed its name or path in Customize+'s tree: <see cref="ProfileFileSystem"/> follows. </summary>
    internal event Action? TreeChanged;

    public ProfileManager(
        TemplateManager templateManager,
        TemplateEditorManager templateEditorManager,
        CplusBridge bridge,
        Logger logger,
        CplusSettings cplusSettings,
        ActorManager actorManager,
        GameObjectService gameObjectService,
        ActorObjectManager objectManager,
        ProfileChanged @event,
        TemplateChanged templateChangedEvent,
        ReloadEvent reloadEvent)
    {
        _templateManager = templateManager;
        _templateEditorManager = templateEditorManager;
        _bridge = bridge;
        _logger = logger;
        _cplusSettings = cplusSettings;
        _actorManager = actorManager;
        _gameObjectService = gameObjectService;
        _objectManager = objectManager;
        _event = @event;
        _mirror = new ProfileMirror(Profiles, _templateManager.GetTemplate, ToActor);
        //the template list is reloaded first on every bridge change (TemplateManager subscribes to it), then announces ReloadedAll here
        _templateChangedEvent = templateChangedEvent;
        _templateChangedEvent.Subscribe(OnTemplateChange, TemplateChanged.Priority.ProfileManager);
        _reloadEvent = reloadEvent;
        _reloadEvent.Subscribe(OnReload, ReloadEvent.Priority.ProfileManager);
        _bridge.ProfileChanged += OnCplusProfileChanged;
        _bridge.TreeChanged += OnCplusTreeChanged;
        _bridge.Tick += OnBridgeTick;

        LoadProfiles();
    }

    public void Dispose()
    {
        _templateChangedEvent.Unsubscribe(OnTemplateChange);
        _reloadEvent.Unsubscribe(OnReload);
        _bridge.ProfileChanged -= OnCplusProfileChanged;
        _bridge.TreeChanged -= OnCplusTreeChanged;
        _bridge.Tick -= OnBridgeTick;
    }

    private ICplusWrites Writes
        => _bridge;

    /// <summary> Read the whole list and the defaults from Customize+ again (empty while it isn't reachable, unchanged when the read fails). </summary>
    public void LoadProfiles()
    {
        if (ApplyList(reload: true))
            _logger.Debug($"Mirrored {Profiles.Count} profiles from Customize+ ({_bridge.State}).");
    }

    public Profile? Create(string name, bool handlePath)
        => Created(Writes.CreateProfile(name, handlePath), "create");

    /// <summary>
    /// Create a new profile by cloning passed profile
    /// </summary>
    /// <returns></returns>
    public Profile? Clone(Profile clone, string name, bool handlePath)
        => IsMirrored(clone) ? Created(Writes.CloneProfile(clone.UniqueId, name, handlePath), "clone") : null;

    /// <summary>
    /// Copy the bones of the given families out of the profile's templates into new templates on a new, disabled profile.
    /// With <paramref name="removeFromSource"/> the bones also leave the source profile.
    /// </summary>
    /// <returns>The new profile, or null if no template of the profile has bones of those families.</returns>
    public Profile? SplitByBoneFamilies(Profile source, IReadOnlySet<BoneData.BoneFamily> families, string newName, bool removeFromSource)
    {
        if (source.IsTemporary)
            throw new InvalidOperationException("Cannot split a temporary profile.");

        //the editor's save would write the removed bones back
        if (_templateEditorManager.IsEditorActive)
            throw new InvalidOperationException("Cannot split a profile while the template editor is open.");

        if (removeFromSource && source.IsWriteProtected)
            throw new InvalidOperationException("Cannot remove bones from a write-protected profile.");

        if (!IsMirrored(source))
            throw new InvalidOperationException("Customize+ does not have this profile.");

        var created = CplusComposer.SplitByBoneFamilies(Writes, source, Profiles, families, newName, removeFromSource);
        if (created == null)
            return null;

        _logger.Debug($"Added new profile {created} by splitting {string.Join(", ", families)} off {source.UniqueId}.");
        return Created(created, "split off");
    }

    /// <summary>
    /// Rename profile
    /// </summary>
    public void Rename(Profile profile, string newName)
    {
        newName = newName.Trim();
        if (profile.Name == newName)
            return;

        Write(profile, "rename", id => Writes.RenameProfile(id, newName));
    }

    /// <summary>
    /// Add character to profile
    /// </summary>
    public bool AddCharacter(Profile profile, ActorIdentifier actorIdentifier)
    {
        if (!actorIdentifier.IsValid || profile.Characters.Any(x => actorIdentifier.MatchesIgnoringOwnership(x)) || profile.IsTemporary)
            return false;

        return Write(profile, "add a character to", id => Writes.AddProfileCharacter(id, CplusConvert.ToData(actorIdentifier)));
    }

    /// <summary>
    /// Delete character from profile
    /// </summary>
    public bool DeleteCharacter(Profile profile, ActorIdentifier actorIdentifier)
    {
        if (!actorIdentifier.IsValid || profile.IsTemporary)
            return false;

        //Customize+ removes by equality with its own identifier, so the one it holds is sent back
        var index = profile.Characters.FindIndex(x => actorIdentifier.MatchesIgnoringOwnership(x));
        if (index < 0 || index >= profile.CplusCharacters.Count)
            return false;

        return Write(profile, "remove a character from", id => Writes.DeleteProfileCharacter(id, profile.CplusCharacters[index]));
    }

    /// <summary>
    /// Delete profile
    /// </summary>
    /// <param name="profile"></param>
    public void Delete(Profile profile)
    {
        if (profile.IsTemporary)
            throw new InvalidOperationException("Cannot delete a temporary profile: Customize+'s IPC set it.");

        Write(profile, "delete", Writes.DeleteProfile);
    }

    /// <summary>
    /// Set write protection state for profile
    /// </summary>
    public void SetWriteProtection(Profile profile, bool value)
    {
        if (profile.IsWriteProtected == value)
            return;

        Write(profile, "write-protect", id => Writes.SetProfileWriteProtection(id, value));
    }

    public void SetEnabled(Profile profile, bool value, bool force = false)
    {
        if (profile.Enabled == value && !force)
            return;

        Write(profile, "enable", id => Writes.SetProfileEnabled(id, value, force));
    }

    public void SetPriority(Profile profile, int value)
    {
        if (profile.Priority == value)
            return;

        Write(profile, "set the priority of", id => Writes.SetProfilePriority(id, value));
    }

    //the writes by index send Customize+'s index of the slot and the template our list shows in it, which Customize+ must still hold there
    public void DeleteTemplate(Profile profile, int templateIndex)
    {
        if (templateIndex >= profile.Templates.Count || templateIndex < 0)
            return;

        _logger.Debug($"Deleting template #{templateIndex} from {profile}...");
        var expected = profile.Templates[templateIndex].UniqueId;
        Write(profile, "remove a template from", id => Writes.DeleteProfileTemplate(id, profile.LiveTemplateIndex(templateIndex), expected));
    }

    public void AddTemplate(Profile profile, Template template)
    {
        if (profile.Templates.Contains(template))
            return;

        Write(profile, "add a template to", id => Writes.AddProfileTemplate(id, template.UniqueId));
    }

    public void ChangeTemplate(Profile profile, int index, Template newTemplate)
    {
        if (index >= profile.Templates.Count || index < 0)
            return;

        if (profile.Templates[index] == newTemplate)
            return;

        var expected = profile.Templates[index].UniqueId;
        Write(profile, "change a template of", id => Writes.ChangeProfileTemplate(id, profile.LiveTemplateIndex(index), expected, newTemplate.UniqueId));
    }

    public void MoveTemplate(Profile profile, int fromIndex, int toIndex)
    {
        if (fromIndex >= profile.Templates.Count || fromIndex < 0 || toIndex < 0)
            return;

        var expected = profile.Templates[fromIndex].UniqueId;
        var liveTo = toIndex < profile.Templates.Count ? profile.LiveTemplateIndex(toIndex) : profile.LiveTemplateIds.Count - 1;
        Write(profile, "move a template of", id => Writes.MoveProfileTemplate(id, profile.LiveTemplateIndex(fromIndex), expected, liveTo));
    }

    public void ToggleTemplate(Profile profile, int index)
    {
        if (index >= profile.Templates.Count || index < 0)
            return;

        var expected = profile.Templates[index].UniqueId;
        Write(profile, "toggle a template of", id => Writes.ToggleProfileTemplate(id, profile.LiveTemplateIndex(index), expected));
    }

    public bool EnableTemplate(Profile profile, Guid templateId)
    {
        if (profile.Templates.All(t => t.UniqueId != templateId))
            return false;

        return Write(profile, "enable a template of", id => Writes.EnableProfileTemplate(id, templateId));
    }

    public bool DisableTemplate(Profile profile, Guid templateId)
    {
        if (profile.Templates.All(t => t.UniqueId != templateId))
            return false;

        return Write(profile, "disable a template of", id => Writes.DisableProfileTemplate(id, templateId));
    }

    public void SetDefaultProfile(Profile? profile)
    {
        if (profile == DefaultProfile || (profile != null && !IsMirrored(profile)))
            return;

        if (!Writes.SetDefaultProfile(profile?.UniqueId))
            _logger.Warning($"Customize+ did not set {profile?.Incognito ?? "no profile"} as default ({_bridge.State}).");
        RefreshDefaults();
    }

    public void SetDefaultLocalPlayerProfile(Profile? profile)
    {
        if (profile == DefaultLocalPlayerProfile || (profile != null && !IsMirrored(profile)))
            return;

        if (!Writes.SetDefaultLocalPlayerProfile(profile?.UniqueId))
            _logger.Warning($"Customize+ did not set {profile?.Incognito ?? "no profile"} as default local player profile ({_bridge.State}).");
        RefreshDefaults();
    }

    //todo: replace with dictionary
    /// <summary>
    /// Returns all enabled profiles which might apply to the given object, by Customize+'s rules, prioritizing temporary profiles.
    /// </summary>
    public IEnumerable<Profile> GetEnabledProfilesByActor(ActorIdentifier actorIdentifier)
    {
        //performance: using textual override for ProfileAppliesTo here to not call
        //GetGameObjectName every time we are trying to check object against profiles

        if (_objectManager.IsInLobby && !_cplusSettings[CplusSetting.ApplyInLobby])
            yield break;

        (actorIdentifier, _) = _gameObjectService.GetTrueActorForSpecialTypeActor(actorIdentifier);

        if (!actorIdentifier.IsValid)
            yield break;

        bool IsProfileAppliesToCurrentActor(Profile profile)
        {
            //default profile check is done later
            if (profile == DefaultProfile)
                return false;

            if (profile == DefaultLocalPlayerProfile)
                return false;

            if (actorIdentifier.Type == IdentifierType.Owned)
            {
                if (profile.IsTemporary)
                    return profile.Characters.Any(x => x.Matches(actorIdentifier));
                else if (!actorIdentifier.IsOwnedByLocalPlayer())
                    return false;
            }

            return profile.Characters.Any(x => x.MatchesIgnoringOwnership(actorIdentifier));
        }

        foreach (var profile in Profiles.OrderByDescending(x => x.Priority))
        {
            if (profile.Enabled && IsProfileAppliesToCurrentActor(profile))
                yield return profile;
        }

        if (DefaultLocalPlayerProfile != null && DefaultLocalPlayerProfile.Enabled)
        {
            var currentPlayer = _actorManager.GetCurrentPlayer();
            if (_objectManager.IsInLobby || (currentPlayer.IsValid && currentPlayer.Matches(actorIdentifier)))
                yield return DefaultLocalPlayerProfile;
        }

        if (DefaultProfile != null &&
            DefaultProfile.Enabled &&
            (actorIdentifier.Type == IdentifierType.Player || actorIdentifier.Type == IdentifierType.Retainer))
            yield return DefaultProfile;
    }

    public IEnumerable<Profile> GetProfilesUsingTemplate(Template template)
    {
        if (template == null)
            yield break;

        foreach (var profile in Profiles.OrderByDescending(x => x.Priority))
            if (profile.Templates.Contains(template))
                yield return profile;
    }

    /// <summary>
    /// Set profile's source and save
    /// </summary>
    internal void SetSource(Profile profile, DataSource source)
    {
        if (profile.Source == source)
            return;

        Write(profile, "set the source of", id => Writes.SetProfileSource(id, source));
    }

    /// <summary>
    /// Move <paramref name="profile"/>'s node in Customize+'s tree, or the folder <paramref name="levelsUp"/> levels above it, to
    /// <paramref name="newPath"/>. Customize+'s tree raises no profile event for it, so the paths are read again here.
    /// </summary>
    internal bool MoveInTree(Profile profile, int levelsUp, string newPath)
    {
        var done = Write(profile, "move", id => Writes.MoveInTree(true, id, levelsUp, newPath));
        RefreshAll();
        return done;
    }

    private bool IsMirrored(Profile profile)
        => _mirror.Get(profile.UniqueId) == profile;

    //ours for a Customize+ character: the same fields, unchecked, since Customize+ checked them
    private ActorIdentifier ToActor(CplusActorData actor)
        => _actorManager.CreateIndividualUnchecked((IdentifierType)actor.Type,
            actor.PlayerName.Length == 0 ? ByteString.Empty : ByteString.FromStringUnsafe(actor.PlayerName, null),
            actor.Value, (ObjectKind)actor.Kind, new NpcId(actor.DataId));

    //Customize+'s event normally updated the mirror already; reading the item again covers a missed or unidentifiable one
    private Profile? Created(Guid? id, string what)
    {
        if (id is not { } created)
        {
            _logger.Warning($"Customize+ did not {what} a profile ({_bridge.State}).");
            return null;
        }

        Refresh(created);
        return _mirror.Get(created);
    }

    private bool Write(Profile profile, string what, Func<Guid, bool> write)
    {
        if (!IsMirrored(profile))
        {
            _logger.Warning($"Cannot {what} profile {profile.UniqueId}: Customize+ does not have it.");
            return false;
        }

        if (!write(profile.UniqueId))
        {
            _logger.Warning($"Customize+ did not {what} profile {profile.UniqueId} ({_bridge.State}).");
            return false;
        }

        Refresh(profile.UniqueId);
        return true;
    }

    //a failed read leaves the mirror as it is: only a Customize+ that is gone empties it
    private void Refresh(Guid id)
    {
        if (_bridge.TryReadProfile(id, out var data))
            Publish(data != null ? _mirror.Apply(data) : _mirror.Remove(id));
        RefreshDefaults();
    }

    private void RefreshAll()
        => ApplyList(reload: false);

    private bool ApplyList(bool reload)
    {
        if (_bridge.ReadProfiles() is not { } profiles || !_bridge.TryReadDefaults(out var defaults))
        {
            _logger.Warning("Reading Customize+'s profiles failed; the list stays as it was.");
            return false;
        }

        Publish(_mirror.ApplyAll(profiles, defaults.Default, defaults.DefaultLocalPlayer, reload));
        return true;
    }

    private void RefreshDefaults()
    {
        if (_bridge.TryReadDefaults(out var defaults))
            Publish(new ProfileMirror.Result(_mirror.ApplyDefaults(defaults.Default, defaults.DefaultLocalPlayer), false));
    }

    /// <summary> Once a second: read again what Customize+ changed without an event (its source, its own saves). </summary>
    private void OnBridgeTick()
    {
        if (_bridge.ReadProfileStamps() is not { } live)
            return;

        var ours = Profiles.Select(p => new CplusStamp(p.UniqueId, p.ModifiedDate, (int)p.Source, p.LiveTemplateIds.Count)).ToList();
        var (wholeList, items) = CplusStamps.Compare(live, ours);
        if (wholeList)
        {
            RefreshAll();
            return;
        }

        foreach (var id in items)
            Refresh(id);
    }

    private void OnCplusProfileChanged(CplusChange change)
    {
        if (change.TypeName == nameof(ProfileChanged.Type.ReloadedAll) || change.ItemId == Guid.Empty)
        {
            ApplyList(change.TypeName == nameof(ProfileChanged.Type.ReloadedAll));
            return;
        }

        Refresh(change.ItemId);
    }

    private void OnCplusTreeChanged(bool isProfile)
    {
        if (isProfile)
            RefreshAll();
    }

    private void Publish(ProfileMirror.Result result)
    {
        if (result.TreeChanged)
        {
            try
            {
                TreeChanged?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.Error($"Updating the profile tree failed:\n{ex}");
            }
        }

        foreach (var arguments in result.Events)
        {
            try
            {
                _event.Invoke(arguments);
            }
            catch (Exception ex)
            {
                _logger.Error($"A ProfileChanged subscriber failed on {arguments.Type}:\n{ex}");
            }
        }
    }

    //a reloaded template list may hold new template objects: build the profiles' lists again from it
    private void OnTemplateChange(in TemplateChanged.Arguments args)
    {
        if (args.Type is TemplateChanged.Type.ReloadedAll)
        {
            LoadProfiles();
            return;
        }

        //a template that reached our list after its profiles did: they left it out, so they are read again to show it
        if (args.Type is TemplateChanged.Type.Created && args.Template is { } created)
            foreach (var id in ProfileMirror.WaitingFor(Profiles, created.UniqueId))
                Refresh(id);
    }

    private void OnReload(in ReloadEvent.Arguments args)
    {
        var type = args.Type;
        if (type != ReloadEvent.Type.ReloadProfiles &&
            type != ReloadEvent.Type.ReloadAll)
            return;

        _logger.Debug("Reload event received");
        LoadProfiles();
    }
}
