using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Events;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// Customize+'s templates, mirrored (<see cref="TemplateMirror"/>): the list is read through the <see cref="CplusBridge"/> and kept
/// current from Customize+'s events, and every change is made by Customize+ on its own template, which saves it. Customize++
/// stores no templates of its own. While Customize+ isn't reachable the list is empty and changes do nothing.
/// Templates not in the list (the editor's working copy, imports being parsed) are changed in memory only.
/// </summary>
public class TemplateManager : IDisposable
{
    private readonly CplusBridge _bridge;
    private readonly Logger _logger;
    private readonly TemplateChanged _event;
    private readonly ReloadEvent _reloadEvent;
    private readonly TemplateMirror _mirror = new();

    public IReadOnlyList<Template> Templates
        => _mirror.Templates;

    /// <summary> A template appeared, went, or changed its name or path in Customize+'s tree: <see cref="TemplateFileSystem"/> follows. </summary>
    internal event Action? TreeChanged;

    public TemplateManager(
        CplusBridge bridge,
        Logger logger,
        TemplateChanged @event,
        ReloadEvent reloadEvent)
    {
        _bridge = bridge;
        _logger = logger;
        _event = @event;
        _reloadEvent = reloadEvent;
        _reloadEvent.Subscribe(OnReload, ReloadEvent.Priority.TemplateManager);
        _bridge.StateChanged += LoadTemplates;
        _bridge.TemplateChanged += OnCplusTemplateChanged;
        _bridge.TreeChanged += OnCplusTreeChanged;
        _bridge.Tick += OnBridgeTick;

        LoadTemplates();
    }

    public void Dispose()
    {
        _reloadEvent.Unsubscribe(OnReload);
        _bridge.StateChanged -= LoadTemplates;
        _bridge.TemplateChanged -= OnCplusTemplateChanged;
        _bridge.TreeChanged -= OnCplusTreeChanged;
        _bridge.Tick -= OnBridgeTick;
    }

    private ICplusWrites Writes
        => _bridge;

    public Template? GetTemplate(Guid templateId)
        => _mirror.Get(templateId);

    /// <summary> Whether <paramref name="template"/> is one of Customize+'s templates as mirrored here, which writes go to. </summary>
    internal bool IsMirrored(Template template)
        => _mirror.Contains(template);

    /// <summary> Read the whole list from Customize+ again (empty while it isn't reachable, unchanged when the read fails). </summary>
    public void LoadTemplates()
    {
        if (ApplyList(reload: true))
            _logger.Debug($"Mirrored {_mirror.Templates.Count} templates from Customize+ ({_bridge.State}).");
    }

    /// <summary> Read every template again, no reload: Customize+ changes some without an event (bones pruned when its editor saves). </summary>
    internal void RefreshAll()
        => ApplyList(reload: false);

    public Template? Create(string name, Dictionary<string, BoneTransform>? bones, bool handlePath)
        => Created(Writes.CreateTemplate(name, bones, handlePath), "create");

    public Template? Create(string name, bool handlePath)
        => Create(name, null, handlePath);

    /// <summary>
    /// Create a new template by cloning passed template. A template Customize+ doesn't have (an import) is created from its bones.
    /// </summary>
    public Template? Clone(Template clone, string name, bool handlePath)
        => IsMirrored(clone)
            ? Created(Writes.CloneTemplate(clone.UniqueId, name, handlePath), "clone")
            : Create(name, clone.Bones.Where(b => b.Value.IsEdited()).ToDictionary(b => b.Key, b => new BoneTransform(b.Value)), handlePath);

    /// <summary>
    /// Move the given bones of <paramref name="source"/> into a new template, removing them from the source
    /// </summary>
    /// <returns>The new template</returns>
    public Template? SplitOff(Template source, IReadOnlyCollection<string> bones, string name)
    {
        if (source.IsWriteProtected)
            throw new InvalidOperationException("Cannot split bones off a write-protected template.");

        //like every other write: the source must be Customize+'s, or its bones would be removed from nothing
        if (!IsMirrored(source))
            throw new InvalidOperationException("Customize+ does not have this template.");

        return Created(CplusComposer.SplitOff(Writes, source, bones, name), "split off");
    }

    /// <summary>
    /// Create a new template combining the bones of <paramref name="ordered"/>, see <see cref="TemplateSplitMerge.Merge"/>. The sources stay as they are.
    /// </summary>
    public Template? Merge(IReadOnlyList<Template> ordered, string name)
        => Created(CplusComposer.Merge(Writes, ordered, name), "merge");

    /// <summary>
    /// Rename template
    /// </summary>
    public void Rename(Template template, string newName)
    {
        newName = newName.Trim();
        if (template.Name == newName)
            return;

        Write(template, "rename", id => Writes.RenameTemplate(id, newName));
    }

    /// <summary>
    /// Delete template
    /// </summary>
    /// <param name="template"></param>
    public void Delete(Template template)
        => Write(template, "delete", Writes.DeleteTemplate);

    /// <summary>
    /// Set write protection state for template
    /// </summary>
    public void SetWriteProtection(Template template, bool value)
    {
        if (template.IsWriteProtected == value)
            return;

        Write(template, "write-protect", id => Writes.SetTemplateWriteProtection(id, value));
    }

    /// <summary>
    /// Make the bones of <paramref name="targetTemplate"/> those of <paramref name="sourceTemplate"/>; Customize+ saves the target.
    /// </summary>
    public void ApplyBoneChangesAndSave(Template targetTemplate, Template sourceTemplate)
    {
        _logger.Debug($"Copying bones from {sourceTemplate.Name} to {targetTemplate.Name}");
        if (IsMirrored(targetTemplate))
        {
            Write(targetTemplate, "save the bones of", id => Writes.SetTemplateBones(id, sourceTemplate.Bones));
            return;
        }

        var deletedBones = targetTemplate.Bones.Keys.Except(sourceTemplate.Bones.Keys).ToList();
        foreach (var kvPair in sourceTemplate.Bones)
            ModifyBoneTransform(targetTemplate, kvPair.Key, kvPair.Value);

        foreach (var boneName in deletedBones)
            DeleteBoneTransform(targetTemplate, boneName);
    }

    /// <summary>
    /// Remove bones from template, saved by Customize+ in one go
    /// </summary>
    public void RemoveBones(Template template, IEnumerable<string> boneNames)
    {
        if (IsMirrored(template))
        {
            if (!CplusComposer.RemoveBones(Writes, template, boneNames))
                _logger.Warning($"Customize+ did not remove bones from template {template.UniqueId}.");
            return;
        }

        foreach (var boneName in boneNames)
            DeleteBoneTransform(template, boneName);
    }

    //Creates, updates or deletes bone transform
    //not to be used on editor-related features by anything but TemplateEditorManager
    //a mirrored template is changed by Customize+ and saved; others (the editor's working copy) in memory only
    public bool ModifyBoneTransform(Template template, string boneName, BoneTransform transform)
    {
        if (IsMirrored(template))
        {
            var bones = new Dictionary<string, BoneTransform>(template.Bones);
            if (transform.IsEdited(true)) //true here to allow values of bones with propagations on to cross 0 during editing
            {
                if (bones.TryGetValue(boneName, out var current) && CplusConvert.SameBone(current, transform))
                    return false;

                bones[boneName] = new BoneTransform(transform);
            }
            else if (!bones.Remove(boneName))
            {
                return false;
            }

            return Write(template, "change a bone of", id => Writes.SetTemplateBones(id, bones));
        }

        if (template.Bones.TryGetValue(boneName, out var boneTransform)
            && boneTransform != null)
        {
            if (boneTransform == transform)
                return false;

            if (transform.IsEdited(true)) //true here to allow values of bones with propagations on to cross 0 during editing
            {
                template.Bones[boneName].UpdateToMatch(transform);

                _logger.Debug($"Updated bone {boneName} on {template.Name}");
                _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.UpdatedBone, template, boneName));
            }
            else
            {
                template.Bones.Remove(boneName);

                _logger.Debug($"Deleted bone {boneName} on {template.Name}");
                _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.DeletedBone, template, boneName));
            }

            return true;
        }
        else
        {

            if (!transform.IsEdited(true)) //true here to allow values of bones with propagations on to cross 0 during editing
                return false;

            template.Bones[boneName] = new BoneTransform(transform);

            _logger.Debug($"Created bone {boneName} on {template.Name}");
            _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.NewBone, template, boneName));
        }

        return true;
    }

    /// <summary>
    /// Set template's source and save
    /// </summary>
    internal void SetSource(Template template, DataSource source)
    {
        if (template.Source == source)
            return;

        Write(template, "set the source of", id => Writes.SetTemplateSource(id, source));
    }

    /// <summary>
    /// Move <paramref name="template"/>'s node in Customize+'s tree, or the folder <paramref name="levelsUp"/> levels above it, to
    /// <paramref name="newPath"/>. Customize+'s tree raises no template event for it, so the paths are read again here.
    /// </summary>
    internal bool MoveInTree(Template template, int levelsUp, string newPath)
    {
        var done = Write(template, "move", id => Writes.MoveInTree(false, id, levelsUp, newPath));
        ApplyList(reload: false);
        return done;
    }

    private void DeleteBoneTransform(Template template, string boneName)
    {
        if (!template.Bones.ContainsKey(boneName))
            return;

        template.Bones.Remove(boneName);

        _logger.Debug($"Deleted bone {boneName} on {template.Name}");
        _event.Invoke(new TemplateChanged.Arguments(TemplateChanged.Type.DeletedBone, template, boneName));
    }

    //Customize+'s event normally updated the mirror already; reading the item again covers a missed or unidentifiable one
    private Template? Created(Guid? id, string what)
    {
        if (id is not { } created)
        {
            _logger.Warning($"Customize+ did not {what} a template ({_bridge.State}).");
            return null;
        }

        Refresh(created);
        return _mirror.Get(created);
    }

    private bool Write(Template template, string what, Func<Guid, bool> write)
    {
        if (!IsMirrored(template))
        {
            _logger.Warning($"Cannot {what} template {template.UniqueId}: Customize+ does not have it.");
            return false;
        }

        if (!write(template.UniqueId))
        {
            _logger.Warning($"Customize+ did not {what} template {template.UniqueId} ({_bridge.State}).");
            return false;
        }

        Refresh(template.UniqueId);
        return true;
    }

    /// <summary> Read one template from Customize+ again. A failed read leaves the mirror as it is: only a Customize+ that is gone empties it. </summary>
    internal void Refresh(Guid id)
    {
        if (_bridge.TryReadTemplate(id, out var data))
            Publish(data != null ? _mirror.Apply(data) : _mirror.Remove(id));
    }

    private bool ApplyList(bool reload)
    {
        if (_bridge.ReadTemplates() is not { } templates)
        {
            _logger.Warning("Reading Customize+'s templates failed; the list stays as it was.");
            return false;
        }

        Publish(_mirror.ApplyAll(templates, reload));
        return true;
    }

    /// <summary> Once a second: read again what Customize+ changed without an event (its source, bones it pruned on its own saves). </summary>
    private void OnBridgeTick()
    {
        if (_bridge.ReadTemplateStamps() is not { } live)
            return;

        var ours = _mirror.Templates.Select(t => new CplusStamp(t.UniqueId, t.ModifiedDate, (int)t.Source, t.Bones.Count)).ToList();
        var (wholeList, items) = CplusStamps.Compare(live, ours);
        if (wholeList)
        {
            ApplyList(reload: false);
            return;
        }

        foreach (var id in items)
            Refresh(id);
    }

    private void OnCplusTemplateChanged(CplusChange change)
    {
        if (change.TypeName == nameof(TemplateChanged.Type.ReloadedAll) || change.ItemId == Guid.Empty)
        {
            ApplyList(change.TypeName == nameof(TemplateChanged.Type.ReloadedAll));
            return;
        }

        //Customize+'s editor events name the edited template, whose own data didn't change: reading it again finds nothing new
        Refresh(change.ItemId);
    }

    private void OnCplusTreeChanged(bool isProfile)
    {
        if (!isProfile)
            ApplyList(reload: false);
    }

    private void Publish(TemplateMirror.Result result)
    {
        if (result.TreeChanged)
        {
            try
            {
                TreeChanged?.Invoke();
            }
            catch (Exception ex)
            {
                _logger.Error($"Updating the template tree failed:\n{ex}");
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
                _logger.Error($"A TemplateChanged subscriber failed on {arguments.Type}:\n{ex}");
            }
        }
    }

    private void OnReload(in ReloadEvent.Arguments args)
    {
        var type = args.Type;
        if (type != ReloadEvent.Type.ReloadTemplates &&
            type != ReloadEvent.Type.ReloadAll)
            return;

        _logger.Debug("Reload event received");
        LoadTemplates();
    }
}
