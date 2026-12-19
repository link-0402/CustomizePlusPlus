using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Enums;
using CustomizePlusPlus.Profiles.Events;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using Penumbra.GameData.Actors;

namespace CustomizePlusPlus.Profiles;

/// <summary>
/// Our copy of Customize+'s profile list, kept in <paramref name="profiles"/>. Keeps one <see cref="Profile"/> per UniqueId and
/// updates it in place (the UI holds references), and works out the ProfileChanged events each update amounts to.
/// A profile's templates are the mirrored <see cref="Template"/> objects (<paramref name="findTemplate"/>); a temporary profile's
/// templates, which Customize+ keeps out of its template list, are copies this mirror holds for that profile alone.
/// Pure: it only sees <see cref="CplusProfileData"/>, so it can be tested without Customize+.
/// </summary>
/// <param name="findTemplate"> A mirrored template by id, null if there is none. </param>
/// <param name="toActor"> Our identifier for a Customize+ character. </param>
internal sealed class ProfileMirror(List<Profile> profiles, Func<Guid, Template?> findTemplate, Func<CplusActorData, ActorIdentifier> toActor)
{
    private readonly Dictionary<Guid, Profile> _byId = [];

    //temporary profile id -> its templates by id
    private readonly Dictionary<Guid, Dictionary<Guid, Template>> _temporaryTemplates = [];

    /// <param name="Events"> What changed, in order, for our ProfileChanged event. </param>
    /// <param name="TreeChanged"> A non-temporary profile appeared, went, or changed its name or tree path. </param>
    public readonly record struct Result(List<ProfileChanged.Arguments> Events, bool TreeChanged);

    public IReadOnlyList<Profile> Profiles
        => profiles;

    public Profile? DefaultProfile { get; private set; }

    public Profile? DefaultLocalPlayerProfile { get; private set; }

    public Profile? Get(Guid id)
        => _byId.GetValueOrDefault(id);

    /// <summary> Bring the whole list and the defaults up to date. With <paramref name="reload"/> only ReloadedAll is reported. </summary>
    public Result ApplyAll(IReadOnlyList<CplusProfileData> data, Guid? defaultProfile, Guid? defaultLocalPlayerProfile, bool reload = false)
    {
        var events = new List<ProfileChanged.Arguments>();
        var tree = false;
        var incoming = new HashSet<Guid>(data.Select(d => d.UniqueId));
        foreach (var removed in profiles.Where(p => !incoming.Contains(p.UniqueId)).ToList())
        {
            Forget(removed);
            events.Add(Removed(removed));
            tree |= !removed.IsTemporary;
        }

        profiles.Clear();
        foreach (var item in data)
        {
            if (_byId.TryGetValue(item.UniqueId, out var profile))
            {
                tree |= Update(profile, item, events);
            }
            else
            {
                profile = Create(item);
                events.Add(Added(profile));
                tree |= !profile.IsTemporary;
            }

            profile.Index = profiles.Count;
            profiles.Add(profile);
        }

        events.AddRange(ApplyDefaults(defaultProfile, defaultLocalPlayerProfile));
        return reload ? new Result([new ProfileChanged.Arguments(ProfileChanged.Type.ReloadedAll, null, null)], true) : new Result(events, tree);
    }

    /// <summary> Add or update one profile; a new one goes to the end, as in Customize+. </summary>
    public Result Apply(CplusProfileData data)
    {
        var events = new List<ProfileChanged.Arguments>();
        if (_byId.TryGetValue(data.UniqueId, out var profile))
            return new Result(events, Update(profile, data, events));

        profile = Create(data);
        profile.Index = profiles.Count;
        profiles.Add(profile);
        events.Add(Added(profile));
        return new Result(events, !profile.IsTemporary);
    }

    public Result Remove(Guid id)
    {
        if (!_byId.TryGetValue(id, out var profile))
            return new Result([], false);

        Forget(profile);
        profiles.Remove(profile);
        for (var i = 0; i < profiles.Count; ++i)
            profiles[i].Index = i;
        return new Result([Removed(profile)], !profile.IsTemporary);
    }

    public List<ProfileChanged.Arguments> ApplyDefaults(Guid? defaultProfile, Guid? defaultLocalPlayerProfile)
    {
        var events = new List<ProfileChanged.Arguments>();
        var next = defaultProfile is { } id ? Get(id) : null;
        if (next != DefaultProfile)
        {
            var previous = DefaultProfile;
            DefaultProfile = next;
            events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.ChangedDefaultProfile, next, previous));
        }

        next = defaultLocalPlayerProfile is { } localId ? Get(localId) : null;
        if (next != DefaultLocalPlayerProfile)
        {
            var previous = DefaultLocalPlayerProfile;
            DefaultLocalPlayerProfile = next;
            events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.ChangedDefaultLocalPlayerProfile, next, previous));
        }

        return events;
    }

    /// <summary> The mirrored profiles naming <paramref name="template"/> among Customize+'s templates without showing it: it wasn't in our list when they were read. </summary>
    public static List<Guid> WaitingFor(IEnumerable<Profile> profiles, Guid template)
        => profiles.Where(p => !p.IsTemporary && p.CplusTemplateIds?.Contains(template) == true && p.Templates.All(t => t.UniqueId != template))
            .Select(p => p.UniqueId).ToList();

    /// <summary>
    /// The events turning <paramref name="old"/> into <paramref name="new"/> (both lists of <paramref name="profile"/>'s templates):
    /// a single move as MovedTemplate (from, to); other reorders of the same length as ChangedTemplate (index, old, new) per slot;
    /// otherwise RemovedTemplate and AddedTemplate per template gone or come.
    /// </summary>
    public static List<ProfileChanged.Arguments> DiffTemplates(Profile profile, IReadOnlyList<Template> old, IReadOnlyList<Template> @new)
    {
        var events = new List<ProfileChanged.Arguments>();
        if (old.SequenceEqual(@new))
            return events;

        if (old.Count == @new.Count)
        {
            var first = 0;
            while (old[first] == @new[first])
                ++first;
            var last = old.Count - 1;
            while (old[last] == @new[last])
                --last;

            if (IsMove(old, @new, first, last))
                events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.MovedTemplate, profile, (first, last)));
            else if (IsMove(old, @new, last, first))
                events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.MovedTemplate, profile, (last, first)));
            else
                for (var i = first; i <= last; ++i)
                {
                    if (old[i] != @new[i])
                        events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.ChangedTemplate, profile, (i, old[i], @new[i])));
                }

            return events;
        }

        var remaining = @new.ToList();
        foreach (var template in old)
        {
            if (!remaining.Remove(template))
                events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.RemovedTemplate, profile, template));
        }

        var gone = old.ToList();
        foreach (var template in @new)
        {
            if (!gone.Remove(template))
                events.Add(new ProfileChanged.Arguments(ProfileChanged.Type.AddedTemplate, profile, template));
        }

        return events;
    }

    //whether @new is old with the element at `from` taken out and put back at `to`, all else unchanged
    private static bool IsMove(IReadOnlyList<Template> old, IReadOnlyList<Template> @new, int from, int to)
    {
        var moved = old.ToList();
        var item = moved[from];
        moved.RemoveAt(from);
        moved.Insert(to, item);
        return moved.SequenceEqual(@new);
    }

    private Profile Create(CplusProfileData data)
    {
        var profile = new Profile { UniqueId = data.UniqueId, Name = data.Name };
        _byId[data.UniqueId] = profile;
        Update(profile, data, null);
        return profile;
    }

    /// <returns> Whether a non-temporary profile's name or tree path changed. </returns>
    private bool Update(Profile profile, CplusProfileData data, List<ProfileChanged.Arguments>? events)
    {
        var tree = false;
        if (profile.Name != data.Name)
        {
            var oldName = profile.Name;
            profile.Name = data.Name;
            events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.Renamed, profile, oldName));
            tree = !data.IsTemporary;
        }

        profile.ProfileType  = (ProfileType)data.ProfileType;
        profile.Source       = (DataSource)data.Source;
        profile.CreationDate = data.CreationDate;
        profile.ModifiedDate = data.ModifiedDate;

        if (profile.Enabled != data.Enabled)
        {
            profile.Enabled = data.Enabled;
            events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.Toggled, profile, data.Enabled));
        }

        if (profile.Priority != data.Priority)
        {
            profile.Priority = data.Priority;
            events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.PriorityChanged, profile, data.Priority));
        }

        if (profile.IsWriteProtected != data.IsWriteProtected)
        {
            profile.IsWriteProtected = data.IsWriteProtected;
            events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.WriteProtection, profile, data.IsWriteProtected));
        }

        UpdateCharacters(profile, data, events);

        var templates = ResolveTemplates(profile, data);
        var templateEvents = DiffTemplates(profile, profile.Templates, templates);
        profile.Templates.Clear();
        profile.Templates.AddRange(templates);
        events?.AddRange(templateEvents);

        foreach (var id in data.DisabledTemplates.Where(id => !profile.DisabledTemplates.Contains(id)).ToList())
        {
            profile.DisabledTemplates.Add(id);
            if (templates.Find(t => t.UniqueId == id) is { } disabled)
                events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.DisabledTemplate, profile, disabled));
        }

        foreach (var id in profile.DisabledTemplates.Where(id => !data.DisabledTemplates.Contains(id)).ToList())
        {
            profile.DisabledTemplates.Remove(id);
            if (templates.Find(t => t.UniqueId == id) is { } enabled)
                events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.EnabledTemplate, profile, enabled));
        }

        if (profile.CplusPath != data.FullPath || profile.CplusFolder != data.FolderPath)
        {
            profile.CplusPath   = data.FullPath;
            profile.CplusFolder = data.FolderPath;
            tree |= !data.IsTemporary;
        }

        return tree;
    }

    private void UpdateCharacters(Profile profile, CplusProfileData data, List<ProfileChanged.Arguments>? events)
    {
        var old = profile.CplusCharacters;
        if (old.SequenceEqual(data.Characters))
            return;

        //ours by Customize+'s, so removed characters are reported with the identifier we had for them
        var known = new Dictionary<CplusActorData, ActorIdentifier>();
        for (var i = 0; i < old.Count && i < profile.Characters.Count; ++i)
            known.TryAdd(old[i], profile.Characters[i]);

        foreach (var removed in old.Where(c => !data.Characters.Contains(c)))
            events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.RemovedCharacter, profile,
                known.TryGetValue(removed, out var ours) ? ours : toActor(removed)));

        var characters = data.Characters.Select(c => known.TryGetValue(c, out var ours) ? ours : toActor(c)).ToList();
        foreach (var added in data.Characters.Zip(characters).Where(pair => !old.Contains(pair.First)).Select(pair => pair.Second))
            events?.Add(new ProfileChanged.Arguments(ProfileChanged.Type.AddedCharacter, profile, added));

        profile.Characters.Clear();
        profile.Characters.AddRange(characters);
        profile.CplusCharacters = data.Characters.ToList();
    }

    private List<Template> ResolveTemplates(Profile profile, CplusProfileData data)
    {
        if (data.TemporaryTemplates is not { } temporary)
        {
            //an id our template list lacks is left out, but Customize+'s indices of the others are kept for the writes by index
            var resolved = new List<Template>();
            var indices = new List<int>();
            for (var i = 0; i < data.Templates.Count; ++i)
            {
                if (findTemplate(data.Templates[i]) is not { } template)
                    continue;

                resolved.Add(template);
                indices.Add(i);
            }

            profile.CplusTemplateIds = data.Templates.ToList();
            profile.CplusTemplateIndices = indices;
            return resolved;
        }

        profile.CplusTemplateIds = temporary.Select(t => t.UniqueId).ToList();
        profile.CplusTemplateIndices = Enumerable.Range(0, temporary.Count).ToList();

        //read-only copies: TemplateManager doesn't know them, so nothing can write to them
        var previous = _temporaryTemplates.GetValueOrDefault(profile.UniqueId) ?? [];
        var current = new Dictionary<Guid, Template>();
        var list = new List<Template>();
        foreach (var item in temporary)
        {
            if (previous.TryGetValue(item.UniqueId, out var copy))
                TemplateMirror.Update(copy, item, null);
            else
                copy = TemplateMirror.Create(item);

            current[item.UniqueId] = copy;
            list.Add(copy);
        }

        _temporaryTemplates[profile.UniqueId] = current;
        return list;
    }

    private void Forget(Profile profile)
    {
        _byId.Remove(profile.UniqueId);
        _temporaryTemplates.Remove(profile.UniqueId);
    }

    private static ProfileChanged.Arguments Added(Profile profile)
        => new(profile.IsTemporary ? ProfileChanged.Type.TemporaryProfileAdded : ProfileChanged.Type.Created, profile, null);

    private static ProfileChanged.Arguments Removed(Profile profile)
        => new(profile.IsTemporary ? ProfileChanged.Type.TemporaryProfileDeleted : ProfileChanged.Type.Deleted, profile, null);
}
