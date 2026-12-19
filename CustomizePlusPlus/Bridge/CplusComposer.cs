using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using BoneFamily = CustomizePlusPlus.Core.Data.BoneData.BoneFamily;

namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Customize++'s own operations that Customize+ has no single method for, made out of Customize+ writes. Each creates
/// everything new before it changes the source, so a failure midway cannot lose bones; a refused write throws
/// <see cref="InvalidOperationException"/> naming the step.
/// </summary>
internal static class CplusComposer
{
    /// <summary> Move the given bones of <paramref name="source"/> into a new template (in the folder <paramref name="name"/> names). </summary>
    /// <returns> The new template's id. </returns>
    public static Guid SplitOff(ICplusWrites writes, Template source, IReadOnlyCollection<string> bones, string name)
    {
        var taken = TemplateSplitMerge.Split(source, bones);
        if (taken.Count == 0)
            throw new InvalidOperationException("None of the bones to split off are in the template.");

        var created = writes.CreateTemplate(name, taken, true) ?? throw Refused("create the new template");
        Require(writes.SetTemplateBones(source.UniqueId, WithoutBones(source, taken.Keys)), "remove the split bones from the source template");
        return created;
    }

    /// <summary> A new template combining the bones of <paramref name="ordered"/>, see <see cref="TemplateSplitMerge.Merge"/>; its id, null if refused. </summary>
    public static Guid? Merge(ICplusWrites writes, IReadOnlyList<Template> ordered, string name)
        => writes.CreateTemplate(name, TemplateSplitMerge.Merge(ordered).Bones, true);

    /// <summary> The template's bones without <paramref name="boneNames"/>, written back in one save. </summary>
    public static bool RemoveBones(ICplusWrites writes, Template template, IEnumerable<string> boneNames)
        => writes.SetTemplateBones(template.UniqueId, WithoutBones(template, boneNames));

    /// <summary>
    /// Copy the bones of the given families out of the profile's templates into new templates on a new, disabled profile with the
    /// source's characters and priority, see <see cref="ProfileSplit"/>. With <paramref name="removeFromSource"/> the bones also
    /// leave the source profile: a template with nothing left is dropped from it, one that is write-protected or shared with
    /// another of <paramref name="profiles"/> is swapped for a "(rest)" copy, any other loses the bones itself.
    /// </summary>
    /// <returns> The new profile's id, or null if no template of the profile has bones of those families. </returns>
    public static Guid? SplitByBoneFamilies(ICplusWrites writes, Profile source, IReadOnlyList<Profile> profiles,
        IReadOnlySet<BoneFamily> families, string newName, bool removeFromSource)
    {
        var parts = ProfileSplit.Plan(source.Templates, families);
        if (parts.Count == 0)
            return null;

        var newTemplates = parts
            .Select(part => writes.CreateTemplate(ProfileSplit.TemplateName(part.Source.Name, part.Families), part.Taken, false)
             ?? throw Refused($"create the template for the bones of {part.Source.Name}"))
            .ToList();

        var profile = writes.CreateProfile(newName, true) ?? throw Refused("create the new profile");
        foreach (var character in source.CplusCharacters)
            writes.AddProfileCharacter(profile, character);
        if (source.Priority != 0)
            Require(writes.SetProfilePriority(profile, source.Priority), "set the new profile's priority");

        for (var i = 0; i < parts.Count; ++i)
        {
            Require(writes.AddProfileTemplate(profile, newTemplates[i]), "add a template to the new profile");
            if (source.DisabledTemplates.Contains(parts[i].Source.UniqueId))
                Require(writes.DisableProfileTemplate(profile, newTemplates[i]), "disable a template on the new profile");
        }

        if (!removeFromSource)
            return profile;

        //first pass: decide and create the "(rest)" copies, so a failure here still leaves the source untouched
        var actions = new ProfileSplit.SourceAction[parts.Count];
        var rests = new Guid[parts.Count];
        for (var i = 0; i < parts.Count; ++i)
        {
            var template = parts[i].Source;
            actions[i] = ProfileSplit.DecideSourceAction(parts[i].Remaining.Count, template.IsWriteProtected,
                profiles.Any(p => p != source && p.Templates.Contains(template)));
            if (actions[i] != ProfileSplit.SourceAction.Swap)
                continue;

            rests[i] = writes.CreateTemplate(ProfileSplit.RestTemplateName(template.Name), parts[i].Remaining, false)
             ?? throw Refused($"create the rest of {template.Name}");
            if (template.IsWriteProtected)
                Require(writes.SetTemplateWriteProtection(rests[i], true), "write-protect a rest template");
        }

        //second pass: change the source. Our lists only follow Customize+'s events, so Customize+'s indices are tracked here.
        var ids = source.LiveTemplateIds.ToList();
        var disabled = source.DisabledTemplates.ToHashSet();
        for (var i = 0; i < parts.Count; ++i)
        {
            var template = parts[i].Source.UniqueId;
            var index = ids.IndexOf(template);
            if (index < 0)
                continue;

            //Customize+ only enables a template the profile still has, so a disabled one is enabled (in the same frame) before it goes
            var wasDisabled = disabled.Contains(template);
            var lastUse = ids.Count(id => id == template) == 1;
            switch (actions[i])
            {
                case ProfileSplit.SourceAction.Remove:
                    if (wasDisabled && lastUse)
                        writes.EnableProfileTemplate(source.UniqueId, template);
                    Require(writes.DeleteProfileTemplate(source.UniqueId, index, template), "remove a template from the source profile");
                    ids.RemoveAt(index);
                    break;
                case ProfileSplit.SourceAction.Swap:
                    if (wasDisabled && lastUse)
                        writes.EnableProfileTemplate(source.UniqueId, template);
                    Require(writes.ChangeProfileTemplate(source.UniqueId, index, template, rests[i]), "swap in a rest template");
                    ids[index] = rests[i];
                    if (wasDisabled)
                        Require(writes.DisableProfileTemplate(source.UniqueId, rests[i]), "disable a rest template");
                    break;
                default:
                    Require(writes.SetTemplateBones(template, parts[i].Remaining), "remove the split bones from a source template");
                    break;
            }
        }

        return profile;
    }

    private static Dictionary<string, BoneTransform> WithoutBones(Template template, IEnumerable<string> boneNames)
    {
        var bones = new Dictionary<string, BoneTransform>(template.Bones);
        foreach (var name in boneNames)
            bones.Remove(name);
        return bones;
    }

    private static void Require(bool done, string step)
    {
        if (!done)
            throw Refused(step);
    }

    private static InvalidOperationException Refused(string step)
        => new($"Customize+ did not {step} (is it running?).");
}
