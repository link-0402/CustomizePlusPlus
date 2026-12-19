using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates.Data;
using BoneFamily = CustomizePlusPlus.Core.Data.BoneData.BoneFamily;

namespace CustomizePlusPlus.Profiles;

/// <summary> Works out which bones of a profile's templates go to a new profile when bone families are split off. </summary>
public static class ProfileSplit
{
    /// <summary> One template's share of a split: the bones going to the new profile and the ones staying, both as copies, and the families of the bones going. </summary>
    public sealed record Part(
        Template Source,
        Dictionary<string, BoneTransform> Taken,
        Dictionary<string, BoneTransform> Remaining,
        IReadOnlyList<BoneFamily> Families);

    /// <summary> What a move does to a source template that lost bones. </summary>
    public enum SourceAction
    {
        /// <summary> Nothing is left, so the profile drops the template (the library keeps it). </summary>
        Remove,

        /// <summary> The template can't be changed for this profile alone, so a "(rest)" copy takes its place. </summary>
        Swap,

        /// <summary> The bones are removed from the template itself. </summary>
        InPlace,
    }

    /// <summary> How a move treats a source template, from the bones it keeps and whether it is write-protected or used by another profile. </summary>
    public static SourceAction DecideSourceAction(int remainingCount, bool isWriteProtected, bool usedByAnotherProfile)
    {
        if (remainingCount == 0)
            return SourceAction.Remove;

        return isWriteProtected || usedByAnotherProfile ? SourceAction.Swap : SourceAction.InPlace;
    }

    /// <summary> Number of bones per family over all the templates, in family order. A bone in two templates counts twice. </summary>
    public static IReadOnlyList<(BoneFamily Family, int Count)> CountFamilies(IEnumerable<Template> templates)
        => templates
            .SelectMany(template => template.Bones.Keys)
            .GroupBy(BoneData.GetBoneFamily)
            .OrderBy(group => (int)group.Key)
            .Select(group => (group.Key, group.Count()))
            .ToList();

    /// <summary> The parts of a split, in template order, leaving out templates without bones of the given families. </summary>
    public static IReadOnlyList<Part> Plan(IReadOnlyList<Template> templates, IReadOnlySet<BoneFamily> families)
    {
        var parts = new List<Part>();
        foreach (var template in templates)
        {
            var taken = new Dictionary<string, BoneTransform>();
            var remaining = new Dictionary<string, BoneTransform>();
            foreach (var (boneName, transform) in template.Bones)
            {
                var target = families.Contains(BoneData.GetBoneFamily(boneName)) ? taken : remaining;
                target[boneName] = new BoneTransform(transform);
            }

            if (taken.Count == 0)
                continue;

            var takenFamilies = taken.Keys.Select(BoneData.GetBoneFamily).Distinct().OrderBy(family => (int)family).ToList();
            parts.Add(new Part(template, taken, remaining, takenFamilies));
        }

        return parts;
    }

    /// <summary> Name of the template holding the bones split off <paramref name="templateName"/>. </summary>
    public static string TemplateName(string templateName, IEnumerable<BoneFamily> families)
        => $"{templateName} ({JoinFamilies(families)})";

    /// <summary> Name of the copy holding the bones left behind when <paramref name="templateName"/> itself can't lose them. </summary>
    public static string RestTemplateName(string templateName)
        => $"{templateName} (rest)";

    /// <summary> Suggested name for the new profile, the source profile's name while no family is picked. </summary>
    public static string ProfileName(string profileName, IEnumerable<BoneFamily> families)
    {
        var joined = JoinFamilies(families);
        return joined.Length == 0 ? profileName : $"{profileName} - {joined}";
    }

    private static string JoinFamilies(IEnumerable<BoneFamily> families)
        => string.Join(", ", families.Distinct().OrderBy(family => (int)family));
}
