using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// Our copy of Customize+'s template list. Keeps one <see cref="Template"/> per UniqueId for as long as Customize+ has it and
/// updates it in place (the UI holds references), and works out the TemplateChanged events each update amounts to.
/// Pure: it only sees <see cref="CplusTemplateData"/>, so it can be tested without Customize+.
/// </summary>
internal sealed class TemplateMirror
{
    private readonly List<Template> _templates = [];
    private readonly Dictionary<Guid, Template> _byId = [];

    /// <param name="Events"> What changed, in order, for our TemplateChanged event. </param>
    /// <param name="TreeChanged"> An item appeared, went, or changed its name or tree path: the folder tree must follow. </param>
    public readonly record struct Result(List<TemplateChanged.Arguments> Events, bool TreeChanged);

    /// <summary> In Customize+'s order. </summary>
    public IReadOnlyList<Template> Templates
        => _templates;

    public Template? Get(Guid id)
        => _byId.GetValueOrDefault(id);

    /// <summary> Whether <paramref name="template"/> itself (not a copy with the same id) is one of the mirrored templates. </summary>
    public bool Contains(Template template)
        => _byId.TryGetValue(template.UniqueId, out var mirrored) && ReferenceEquals(mirrored, template);

    /// <summary> Bring the whole list up to <paramref name="data"/>. With <paramref name="reload"/> only ReloadedAll is reported. </summary>
    public Result ApplyAll(IReadOnlyList<CplusTemplateData> data, bool reload = false)
    {
        var events = new List<TemplateChanged.Arguments>();
        var tree = false;
        var incoming = new HashSet<Guid>(data.Select(d => d.UniqueId));
        foreach (var removed in _templates.Where(t => !incoming.Contains(t.UniqueId)).ToList())
        {
            _byId.Remove(removed.UniqueId);
            events.Add(new TemplateChanged.Arguments(TemplateChanged.Type.Deleted, removed, null));
            tree = true;
        }

        _templates.Clear();
        foreach (var item in data)
        {
            if (_byId.TryGetValue(item.UniqueId, out var template))
            {
                tree |= Update(template, item, events);
            }
            else
            {
                template = Create(item);
                _byId[item.UniqueId] = template;
                events.Add(new TemplateChanged.Arguments(TemplateChanged.Type.Created, template, null));
                tree = true;
            }

            template.Index = _templates.Count;
            _templates.Add(template);
        }

        return reload ? new Result([new TemplateChanged.Arguments(TemplateChanged.Type.ReloadedAll, null, null)], true) : new Result(events, tree);
    }

    /// <summary> Add or update one template; a new one goes to the end, as in Customize+. </summary>
    public Result Apply(CplusTemplateData data)
    {
        var events = new List<TemplateChanged.Arguments>();
        if (_byId.TryGetValue(data.UniqueId, out var template))
            return new Result(events, Update(template, data, events));

        template = Create(data);
        template.Index = _templates.Count;
        _templates.Add(template);
        _byId[data.UniqueId] = template;
        events.Add(new TemplateChanged.Arguments(TemplateChanged.Type.Created, template, null));
        return new Result(events, true);
    }

    public Result Remove(Guid id)
    {
        if (!_byId.Remove(id, out var template))
            return new Result([], false);

        _templates.Remove(template);
        for (var i = 0; i < _templates.Count; ++i)
            _templates[i].Index = i;
        return new Result([new TemplateChanged.Arguments(TemplateChanged.Type.Deleted, template, null)], true);
    }

    public static Template Create(CplusTemplateData data)
    {
        var template = new Template { UniqueId = data.UniqueId };
        Update(template, data, null);
        return template;
    }

    /// <summary> Copy <paramref name="data"/> into <paramref name="template"/>, reporting each change into <paramref name="events"/> if given. </summary>
    /// <returns> Whether the name or tree path changed. </returns>
    public static bool Update(Template template, CplusTemplateData data, List<TemplateChanged.Arguments>? events)
    {
        var tree = false;
        if (template.Name != data.Name)
        {
            var oldName = template.Name;
            template.Name = data.Name;
            events?.Add(new TemplateChanged.Arguments(TemplateChanged.Type.Renamed, template, oldName));
            tree = true;
        }

        if (template.IsWriteProtected != data.IsWriteProtected)
        {
            template.IsWriteProtected = data.IsWriteProtected;
            events?.Add(new TemplateChanged.Arguments(TemplateChanged.Type.WriteProtection, template, data.IsWriteProtected));
        }

        template.Source       = (DataSource)data.Source;
        template.CreationDate = data.CreationDate;
        template.ModifiedDate = data.ModifiedDate;

        foreach (var name in template.Bones.Keys.Where(name => !data.Bones.ContainsKey(name)).ToList())
        {
            template.Bones.Remove(name);
            events?.Add(new TemplateChanged.Arguments(TemplateChanged.Type.DeletedBone, template, name));
        }

        foreach (var (name, boneData) in data.Bones)
        {
            var incoming = CplusConvert.ToBone(boneData);
            if (!template.Bones.TryGetValue(name, out var bone))
            {
                template.Bones[name] = incoming;
                events?.Add(new TemplateChanged.Arguments(TemplateChanged.Type.NewBone, template, name));
            }
            else if (!CplusConvert.SameBone(bone, incoming))
            {
                bone.UpdateToMatch(incoming); //the same object: the editor and the UI may hold it
                events?.Add(new TemplateChanged.Arguments(TemplateChanged.Type.UpdatedBone, template, name));
            }
        }

        if (template.CplusPath != data.FullPath || template.CplusFolder != data.FolderPath)
        {
            template.CplusPath   = data.FullPath;
            template.CplusFolder = data.FolderPath;
            tree = true;
        }

        return tree;
    }
}
