using System.Collections;
using Dalamud.Game.ClientState.Keys;
using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Copies Customize+'s live objects into the Cplus*Data records, and builds the two value types the writes send back
/// (BoneTransform, ActorIdentifier). Read on the framework thread: Customize+ changes its lists there.
/// </summary>
internal sealed class CplusReader(CplusBinding binding)
{
    public List<CplusTemplateData> ReadTemplates(object templateManager)
        => Items(binding.Get(M.TmTemplates, templateManager)).Select(ReadTemplate).ToList();

    public List<CplusProfileData> ReadProfiles(object profileManager)
        => Items(binding.Get(M.PmProfiles, profileManager)).Select(ReadProfile).ToList();

    public List<CplusStamp> ReadTemplateStamps(object templateManager)
        => Items(binding.Get(M.TmTemplates, templateManager)).Select(t => new CplusStamp((Guid)binding.Get(M.TemplateUniqueId, t)!,
            (DateTimeOffset)binding.Get(M.TemplateModifiedDate, t)!, Convert.ToInt32(binding.Get(M.TemplateSource, t)),
            BoneCount(binding.Get(M.TemplateBones, t)))).ToList();

    /// <summary> The bones <see cref="ReadBones"/> reads from a template's bone dictionary: its entries that aren't null. </summary>
    internal static int BoneCount(object? bones)
    {
        var count = 0;
        if (bones is IDictionary source)
        {
            foreach (DictionaryEntry entry in source)
            {
                if (entry.Value != null)
                    ++count;
            }
        }

        return count;
    }

    public List<CplusStamp> ReadProfileStamps(object profileManager)
        => Items(binding.Get(M.PmProfiles, profileManager)).Select(p => new CplusStamp((Guid)binding.Get(M.ProfileUniqueId, p)!,
            (DateTimeOffset)binding.Get(M.ProfileModifiedDate, p)!, Convert.ToInt32(binding.Get(M.ProfileSource, p)),
            (binding.Get(M.ProfileTemplates, p) as ICollection)?.Count ?? 0)).ToList();

    public Guid? ReadDefaultProfileId(object profileManager)
        => ProfileId(binding.Get(M.PmDefaultProfile, profileManager));

    public Guid? ReadDefaultLocalPlayerProfileId(object profileManager)
        => ProfileId(binding.Get(M.PmDefaultLocalPlayerProfile, profileManager));

    /// <summary> A template's bones; also of one outside the template list, such as the editor's copy. </summary>
    public Dictionary<string, CplusBoneData> ReadBones(object template)
    {
        var bones = new Dictionary<string, CplusBoneData>();
        if (binding.Get(M.TemplateBones, template) is IDictionary source)
        {
            foreach (DictionaryEntry entry in source)
            {
                if (entry.Value != null)
                    bones[(string)entry.Key] = ReadBone(entry.Value);
            }
        }

        return bones;
    }

    public CplusTemplateData ReadTemplate(object template)
    {
        var bones = ReadBones(template);
        var (fullPath, folder) = ReadPath(template, M.TemplatePath, M.TemplateNode);
        return new CplusTemplateData(
            (Guid)binding.Get(M.TemplateUniqueId, template)!,
            (string?)binding.Get(M.TemplateName, template) ?? string.Empty,
            bones,
            (bool)binding.Get(M.TemplateIsWriteProtected, template)!,
            Convert.ToInt32(binding.Get(M.TemplateSource, template)),
            (DateTimeOffset)binding.Get(M.TemplateCreationDate, template)!,
            (DateTimeOffset)binding.Get(M.TemplateModifiedDate, template)!,
            fullPath,
            folder);
    }

    public CplusProfileData ReadProfile(object profile)
    {
        var templateObjects = Items(binding.Get(M.ProfileTemplates, profile)).ToList();
        var templates = templateObjects.Select(t => (Guid)binding.Get(M.TemplateUniqueId, t)!).ToList();
        var disabled = binding.Get(M.ProfileDisabledTemplates, profile) is IEnumerable<Guid> ids ? ids.ToHashSet() : [];
        var characters = Items(binding.Get(M.ProfileCharacters, profile)).Select(ReadActor).ToList();
        var (fullPath, folder) = ReadPath(profile, M.ProfilePath, M.ProfileNode);
        var isTemporary = (bool)binding.Get(M.ProfileIsTemporary, profile)!;
        return new CplusProfileData(
            (Guid)binding.Get(M.ProfileUniqueId, profile)!,
            (string?)binding.Get(M.ProfileName, profile) ?? string.Empty,
            templates,
            disabled,
            characters,
            (bool)binding.Get(M.ProfileEnabled, profile)!,
            (int)binding.Get(M.ProfilePriority, profile)!,
            Convert.ToInt32(binding.Get(M.ProfileProfileType, profile)),
            (bool)binding.Get(M.ProfileIsWriteProtected, profile)!,
            isTemporary,
            Convert.ToInt32(binding.Get(M.ProfileSource, profile)),
            (DateTimeOffset)binding.Get(M.ProfileCreationDate, profile)!,
            (DateTimeOffset)binding.Get(M.ProfileModifiedDate, profile)!,
            fullPath,
            folder,
            isTemporary ? templateObjects.Select(ReadTemplate).ToList() : null); //not in the template list, so copied here
    }

    public CplusBoneData ReadBone(object bone)
        => new(
            (Vector3)binding.Get(M.BoneTranslation, bone)!,
            (Vector3)binding.Get(M.BoneRotation, bone)!,
            (Vector3)binding.Get(M.BoneScaling, bone)!,
            (Vector3)binding.Get(M.BoneChildScaling, bone)!,
            (bool)binding.Get(M.BonePropagateTranslation, bone)!,
            (bool)binding.Get(M.BonePropagateRotation, bone)!,
            (bool)binding.Get(M.BonePropagateScale, bone)!,
            (bool)binding.Get(M.BoneChildScalingIndependent, bone)!);

    /// <param name="actor"> A boxed Customize+ <c>ActorIdentifier</c>. </param>
    public CplusActorData ReadActor(object actor)
    {
        var name = binding.Get(M.ActorPlayerName, actor);
        return new CplusActorData(
            Convert.ToInt32(binding.Get(M.ActorType, actor)),
            name == null ? string.Empty : (string?)binding.Call(M.ByteStringToString, name) ?? string.Empty,
            (ushort)binding.Get(M.ObjectIndexValue, binding.Get(M.ActorIndex, actor))!,
            Convert.ToInt32(binding.Get(M.ActorKind, actor)),
            (uint)binding.Get(M.NpcIdValue, binding.Get(M.ActorDataId, actor))!);
    }

    /// <summary> A new Customize+ <c>BoneTransform</c> holding <paramref name="bone"/>. </summary>
    public object ToBoneTransform(CplusBoneData bone)
    {
        var transform = binding.New(M.BoneNew);
        binding.Set(M.BoneTranslation, transform, bone.Translation);
        binding.Set(M.BoneRotation, transform, bone.Rotation);
        binding.Set(M.BoneScaling, transform, bone.Scaling);
        binding.Set(M.BoneChildScaling, transform, bone.ChildScaling);
        binding.Set(M.BonePropagateTranslation, transform, bone.PropagateTranslation);
        binding.Set(M.BonePropagateRotation, transform, bone.PropagateRotation);
        binding.Set(M.BonePropagateScale, transform, bone.PropagateScale);
        binding.Set(M.BoneChildScalingIndependent, transform, bone.ChildScalingIndependent);
        return transform;
    }

    /// <summary>
    /// Rebuild a Customize+ <c>ActorIdentifier</c> with Customize+'s own <c>ActorManager</c>, which checks the fields
    /// (names, worlds, NPC ids). False with an invalid identifier when they don't pass.
    /// </summary>
    public bool TryToActorIdentifier(object actorManager, CplusActorData actor, out object identifier)
    {
        var name = binding.Call(M.ByteStringFromString, null, actor.PlayerName, null);
        var dataId = binding.New(M.NpcIdNew, actor.DataId);
        identifier = binding.Call(M.AmCreateIndividual, actorManager, actor.Type, name, actor.Value, actor.Kind, dataId)!;
        return (bool)binding.Get(M.ActorIsValid, identifier)!;
    }

    /// <summary> Customize+'s Luna <c>DoubleModifier</c> as ours: the same two Dalamud virtual keys. </summary>
    public DoubleModifier ReadDoubleModifier(object modifier)
        => new(ReadModifierKey(binding.Get(M.DoubleModifierFirst, modifier)!), ReadModifierKey(binding.Get(M.DoubleModifierSecond, modifier)!));

    /// <summary> Ours as Customize+'s Luna <c>DoubleModifier</c>. </summary>
    public object ToDoubleModifier(DoubleModifier modifier)
        => binding.New(M.DoubleModifierNew, binding.New(M.ModifierHotkeyNew, (int)modifier.Modifier1.Modifier),
            binding.New(M.ModifierHotkeyNew, (int)modifier.Modifier2.Modifier));

    //VirtualKey is Dalamud's, which Customize+ shares with us in game; read as its number all the same
    private ModifierHotkey ReadModifierKey(object hotkey)
        => new((VirtualKey)Convert.ToInt32(binding.Get(M.ModifierHotkeyKey, hotkey)));

    private Guid? ProfileId(object? profile)
        => profile == null ? null : (Guid)binding.Get(M.ProfileUniqueId, profile)!;

    //the node gives the live tree position; without one (temporary profiles) fall back to the path saved with the item
    private (string FullPath, string Folder) ReadPath(object item, CplusMember pathMember, CplusMember nodeMember)
    {
        if (binding.Get(nodeMember, item) is { } node)
        {
            var parent = binding.Get(M.NodeParent, node);
            var folder = parent == null || (bool)binding.Get(M.NodeIsRoot, parent)!
                ? string.Empty
                : (string?)binding.Get(M.NodeFullPath, parent) ?? string.Empty;
            return ((string?)binding.Get(M.NodeFullPath, node) ?? string.Empty, folder);
        }

        if (binding.Get(pathMember, item) is not { } path)
            return (string.Empty, string.Empty);

        return ((string?)binding.Get(M.DataPathCurrentPath, path) ?? string.Empty, (string?)binding.Get(M.DataPathFolder, path) ?? string.Empty);
    }

    private static IEnumerable<object> Items(object? list)
        => list is IEnumerable items ? items.Cast<object>().ToList() : [];
}
