using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// The unsaved edits of an editor session Customize+ ended from outside (its own window, a reload or update of Customize+), kept
/// until the user resumes or discards them: only what the session changed against the template as it started, so a resume puts
/// them on top of the template as it is then, and changes saved meanwhile in Customize+'s own window stay.
/// </summary>
public sealed class HeldEdits
{
    public Guid TemplateId { get; }

    /// <summary> The template's name when the edits were held, for when Customize+ no longer has it. </summary>
    public string TemplateName { get; }

    /// <summary> Each bone the session changed: its new transform (a copy), or null for a bone the session took out. </summary>
    public IReadOnlyDictionary<string, BoneTransform?> Changes { get; }

    /// <summary> Why the session ended. </summary>
    public string Reason { get; }

    private HeldEdits(Guid templateId, string templateName, IReadOnlyDictionary<string, BoneTransform?> changes, string reason)
    {
        TemplateId = templateId;
        TemplateName = templateName;
        Changes = changes;
        Reason = reason;
    }

    /// <summary>
    /// The edits to hold of a session that started from <paramref name="baseline"/> and ended at <paramref name="working"/>; null when
    /// it changed nothing, or when <paramref name="saved"/> (the template as Customize+ has it now, null if unknown) already is the
    /// working copy, as after a save in Customize+'s own window. Bones that edit nothing count as absent.
    /// </summary>
    internal static HeldEdits? Of(Guid templateId, string templateName, IReadOnlyDictionary<string, BoneTransform> baseline,
        IReadOnlyDictionary<string, BoneTransform> working, IReadOnlyDictionary<string, BoneTransform>? saved, string reason)
    {
        if (saved != null && EditorPreviewSync.SameEdits(saved, working))
            return null;

        var changes = new Dictionary<string, BoneTransform?>();
        foreach (var bone in baseline.Keys.Union(working.Keys))
        {
            var before = Edited(baseline, bone);
            var after = Edited(working, bone);
            if (before == null && after == null || before != null && after != null && CplusConvert.SameBone(before, after))
                continue;

            changes[bone] = after?.DeepCopy();
        }

        return changes.Count > 0 ? new HeldEdits(templateId, templateName, changes, reason) : null;
    }

    /// <summary> <paramref name="current"/> with the held changes on top, as new transforms. </summary>
    internal Dictionary<string, BoneTransform> ApplyTo(IReadOnlyDictionary<string, BoneTransform> current)
    {
        var bones = current.ToDictionary(b => b.Key, b => b.Value.DeepCopy());
        foreach (var (bone, transform) in Changes)
        {
            if (transform == null)
                bones.Remove(bone);
            else
                bones[bone] = transform.DeepCopy();
        }

        return bones;
    }

    private static BoneTransform? Edited(IReadOnlyDictionary<string, BoneTransform> bones, string bone)
        => bones.TryGetValue(bone, out var transform) && transform != null && transform.IsEdited(true) ? transform : null;
}

/// <summary> The held edits, one per template: a newer hold of a template replaces its older one. </summary>
internal sealed class HeldEditsStore
{
    private readonly Dictionary<Guid, HeldEdits> _byTemplate = [];

    public IReadOnlyCollection<HeldEdits> All
        => _byTemplate.Values;

    public HeldEdits? Of(Guid template)
        => _byTemplate.GetValueOrDefault(template);

    public void Hold(HeldEdits edits)
        => _byTemplate[edits.TemplateId] = edits;

    /// <summary> Let go of the template's held edits: discarded, resumed, or a session on the template saved. False if it had none. </summary>
    public bool Remove(Guid template)
        => _byTemplate.Remove(template);
}
