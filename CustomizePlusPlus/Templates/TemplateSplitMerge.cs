using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.Templates.Data;

namespace CustomizePlusPlus.Templates;

/// <summary> Works out the bones of a template split off another one, and of a template combining several. </summary>
public static class TemplateSplitMerge
{
    /// <summary> The attribute groups a merge takes from one template each. Child scaling goes with Scale. </summary>
    private static readonly BoneAttribute[] Groups = [BoneAttribute.Position, BoneAttribute.Rotation, BoneAttribute.Scale];

    /// <summary> Copies of the bones of <paramref name="source"/> named in <paramref name="bones"/>, skipping names it doesn't have. </summary>
    public static Dictionary<string, BoneTransform> Split(Template source, IReadOnlyCollection<string> bones)
    {
        var taken = new Dictionary<string, BoneTransform>();
        foreach (var bone in bones)
        {
            if (source.Bones.TryGetValue(bone, out var transform))
                taken[bone] = new BoneTransform(transform);
        }

        return taken;
    }

    /// <summary>
    /// The bones of <paramref name="ordered"/> combined per attribute: a bone's position, rotation and scale each come from the first
    /// template in the list that edits them. Every later template editing the same bone attribute is a conflict, listed once per bone
    /// and attribute. The result holds new transforms only, never the templates' own.
    /// </summary>
    public static (Dictionary<string, BoneTransform> Bones, IReadOnlyList<(string Bone, BoneAttribute Attribute)> Conflicts) Merge(
        IReadOnlyList<Template> ordered)
    {
        var bones = new Dictionary<string, BoneTransform>();
        var taken = new HashSet<(string, BoneAttribute)>();
        var reported = new HashSet<(string, BoneAttribute)>();
        var conflicts = new List<(string Bone, BoneAttribute Attribute)>();
        foreach (var template in ordered)
        {
            foreach (var (bone, transform) in template.Bones)
            {
                foreach (var attribute in Groups)
                {
                    if (!IsEdited(transform, attribute))
                        continue;

                    if (!taken.Add((bone, attribute)))
                    {
                        if (reported.Add((bone, attribute)))
                            conflicts.Add((bone, attribute));
                        continue;
                    }

                    if (!bones.TryGetValue(bone, out var merged))
                        bones[bone] = merged = new BoneTransform();
                    CopyAttribute(transform, merged, attribute);
                }
            }
        }

        return (bones, conflicts);
    }

    /// <summary> Whether <paramref name="transform"/> edits <paramref name="attribute"/>, with the tolerances of <see cref="BoneTransform.IsEdited"/>. Propagation alone counts. </summary>
    private static bool IsEdited(BoneTransform transform, BoneAttribute attribute)
        => attribute switch
        {
            BoneAttribute.Position => transform.PropagateTranslation || !transform.Translation.IsApproximately(Vector3.Zero, 0.00001f),
            BoneAttribute.Rotation => transform.PropagateRotation || !transform.Rotation.IsApproximately(Vector3.Zero, 0.1f),
            BoneAttribute.Scale => transform.PropagateScale
                || !transform.Scaling.IsApproximately(Vector3.One, 0.00001f)
                || (transform.ChildScalingIndependent && !transform.ChildScaling.IsApproximately(Vector3.One, 0.00001f)),
            _ => false,
        };

    //fields are set directly: UpdateAttribute(Scale) would drop the child scaling of a bone that doesn't propagate its scale
    private static void CopyAttribute(BoneTransform from, BoneTransform to, BoneAttribute attribute)
    {
        switch (attribute)
        {
            case BoneAttribute.Position:
                to.Translation = from.Translation;
                to.PropagateTranslation = from.PropagateTranslation;
                break;
            case BoneAttribute.Rotation:
                to.Rotation = from.Rotation;
                to.PropagateRotation = from.PropagateRotation;
                break;
            case BoneAttribute.Scale:
                to.Scaling = from.Scaling;
                to.PropagateScale = from.PropagateScale;
                to.ChildScaling = from.ChildScaling;
                to.ChildScalingIndependent = from.ChildScalingIndependent;
                break;
        }
    }
}
