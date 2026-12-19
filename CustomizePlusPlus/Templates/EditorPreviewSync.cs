using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// Keeps Customize+'s editor (the preview) holding what our editor's working copy holds, sending only the bones that differ.
/// It models Customize+'s copy the way its ModifyBoneTransform changes it: a transform that edits something (propagation
/// counts) sets the bone, any other removes it. Customize+ has no gate on the root bone, so it goes like any other.
/// </summary>
internal sealed class EditorPreviewSync
{
    private readonly Dictionary<string, BoneTransform> _sent = new();

    /// <summary> What Customize+'s editor holds, as far as this knows. </summary>
    public IReadOnlyDictionary<string, BoneTransform> Sent
        => _sent;

    /// <summary> Customize+'s editor starts as a copy of the template it edits. </summary>
    public void Reset(IReadOnlyDictionary<string, BoneTransform>? bones)
    {
        _sent.Clear();
        if (bones == null)
            return;

        foreach (var (name, bone) in bones)
            _sent[name] = new BoneTransform(bone);
    }

    /// <summary> The bones to send so Customize+ holds <paramref name="working"/>: changed edited bones as they are, a default transform for a bone to drop. </summary>
    public List<(string Bone, BoneTransform Transform)> Plan(IReadOnlyDictionary<string, BoneTransform> working)
    {
        List<(string, BoneTransform)> plan = [];
        foreach (var (name, bone) in working)
        {
            var sent = _sent.GetValueOrDefault(name);
            if (bone.IsEdited(true))
            {
                if (sent == null || !CplusConvert.SameBone(sent, bone))
                    plan.Add((name, bone));
            }
            else if (sent != null)
            {
                plan.Add((name, new BoneTransform()));
            }
        }

        foreach (var name in _sent.Keys)
            if (!working.ContainsKey(name))
                plan.Add((name, new BoneTransform()));

        return plan;
    }

    /// <summary>
    /// Send the plan for <paramref name="working"/>. A refused bone is sent again next time, except a removal: Customize+ refuses
    /// to remove a bone only when it doesn't have it. A failed send (null: the call threw) changes nothing and is sent again.
    /// </summary>
    /// <returns> How many bones were sent. </returns>
    public int Push(IReadOnlyDictionary<string, BoneTransform> working, Func<string, BoneTransform, bool?> send)
    {
        var count = 0;
        foreach (var (name, transform) in Plan(working))
        {
            var removes = !transform.IsEdited(true);
            var sent = send(name, transform);
            if (sent == null)
                continue;
            if (sent.Value)
                ++count;
            else if (!removes)
                continue;

            if (removes)
                _sent.Remove(name);
            else
                _sent[name] = new BoneTransform(transform);
        }

        return count;
    }

    /// <summary> Whether <paramref name="a"/> and <paramref name="b"/> edit the same bones the same way; bones that edit nothing count as absent. </summary>
    public static bool SameEdits(IReadOnlyDictionary<string, BoneTransform> a, IReadOnlyDictionary<string, BoneTransform> b)
    {
        static bool Covered(IReadOnlyDictionary<string, BoneTransform> from, IReadOnlyDictionary<string, BoneTransform> into)
            => from.Where(x => x.Value.IsEdited(true))
                .All(x => into.TryGetValue(x.Key, out var other) && other.IsEdited(true) && CplusConvert.SameBone(x.Value, other));

        return Covered(a, b) && Covered(b, a);
    }
}
