using CustomizePlusPlus.Core.Data;
using System.Collections.Immutable;

namespace CustomizePlusPlus.Templates;

internal sealed class TemplateEditorSnapshot : IEquatable<TemplateEditorSnapshot>
{
    public IReadOnlyDictionary<string, BoneTransformState> Bones { get; }

    /// <summary>
    /// The per-bone edit logs at this point. Compared by reference: the editor only replaces the dictionary when a log changes.
    /// </summary>
    public ImmutableDictionary<string, ImmutableList<BoneEditEntry>> EditLogs { get; }

    private TemplateEditorSnapshot(Dictionary<string, BoneTransformState> bones, ImmutableDictionary<string, ImmutableList<BoneEditEntry>> editLogs)
    {
        Bones = bones;
        EditLogs = editLogs;
    }

    public static TemplateEditorSnapshot Capture(IReadOnlyDictionary<string, BoneTransform> bones)
        => Capture(bones, BoneEditLog.EmptyLogs);

    public static TemplateEditorSnapshot Capture(
        IReadOnlyDictionary<string, BoneTransform> bones,
        ImmutableDictionary<string, ImmutableList<BoneEditEntry>> editLogs)
    {
        return new TemplateEditorSnapshot(bones.ToDictionary(
            x => x.Key,
            x => BoneTransformState.Capture(x.Value)), editLogs);
    }

    public Dictionary<string, BoneTransform> CreateTransforms()
        => Bones.ToDictionary(x => x.Key, x => x.Value.CreateTransform());

    public bool Equals(TemplateEditorSnapshot? other)
        => other != null && ReferenceEquals(EditLogs, other.EditLogs) && BonesEqual(other);

    /// <summary> Whether both snapshots hold the same bone values, whatever their edit logs. </summary>
    public bool BonesEqual(TemplateEditorSnapshot? other)
    {
        if (ReferenceEquals(this, other))
            return true;

        if (other == null || Bones.Count != other.Bones.Count)
            return false;

        return Bones.All(x => other.Bones.TryGetValue(x.Key, out var value) && value == x.Value);
    }

    public override bool Equals(object? obj)
        => obj is TemplateEditorSnapshot other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var bone in Bones.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            hash.Add(bone.Key, StringComparer.Ordinal);
            hash.Add(bone.Value);
        }

        return hash.ToHashCode();
    }
}

internal readonly record struct BoneTransformState(
    Vector3 Translation,
    Vector3 Rotation,
    Vector3 Scaling,
    Vector3 ChildScaling,
    bool PropagateTranslation,
    bool PropagateRotation,
    bool PropagateScale,
    bool ChildScalingIndependent)
{
    public static BoneTransformState Capture(BoneTransform transform)
        => new(
            transform.Translation,
            transform.Rotation,
            transform.Scaling,
            transform.ChildScaling,
            transform.PropagateTranslation,
            transform.PropagateRotation,
            transform.PropagateScale,
            transform.ChildScalingIndependent);

    public BoneTransform CreateTransform()
        => new()
        {
            Translation = Translation,
            Rotation = Rotation,
            Scaling = Scaling,
            ChildScaling = ChildScaling,
            PropagateTranslation = PropagateTranslation,
            PropagateRotation = PropagateRotation,
            PropagateScale = PropagateScale,
            ChildScalingIndependent = ChildScalingIndependent,
        };
}
