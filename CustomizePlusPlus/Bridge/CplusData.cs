namespace CustomizePlusPlus.Bridge;

// Plain copies of Customize+'s data, made by CplusReader. Enums cross as their integer values (Customize+'s DataSource and
// ProfileType, Penumbra.GameData's IdentifierType, Dalamud's ObjectKind); their types on our side have the same values.

/// <summary> A copy of one Customize+ <c>BoneTransform</c>. </summary>
internal sealed record CplusBoneData(
    Vector3 Translation,
    Vector3 Rotation,
    Vector3 Scaling,
    Vector3 ChildScaling,
    bool PropagateTranslation,
    bool PropagateRotation,
    bool PropagateScale,
    bool ChildScalingIndependent);

/// <summary> A copy of one Customize+ <c>ActorIdentifier</c>, as the fields <c>ActorManager.CreateIndividual</c> takes back. </summary>
/// <param name="Type"> Penumbra.GameData <c>IdentifierType</c>. </param>
/// <param name="Value"> The identifier's shared 16-bit field: home world (Player, Owned), object index (Npc, UnkObject), screen actor (Special) or retainer type (Retainer). </param>
/// <param name="Kind"> Dalamud <c>ObjectKind</c> (Npc, Owned). </param>
/// <param name="DataId"> NPC data id (Npc, Owned). </param>
internal sealed record CplusActorData(int Type, string PlayerName, ushort Value, int Kind, uint DataId);

/// <summary> A copy of one Customize+ template. </summary>
/// <param name="FullPath"> Path in Customize+'s template tree, folders and name ("Folder/Sub/Name"). </param>
/// <param name="FolderPath"> The containing folder's path, empty at the root. </param>
internal sealed record CplusTemplateData(
    Guid UniqueId,
    string Name,
    IReadOnlyDictionary<string, CplusBoneData> Bones,
    bool IsWriteProtected,
    int Source,
    DateTimeOffset CreationDate,
    DateTimeOffset ModifiedDate,
    string FullPath,
    string FolderPath);

/// <summary> A copy of one Customize+ profile. Templates are referenced by id, in the profile's order. </summary>
/// <param name="TemporaryTemplates">
/// Temporary profiles only (set by IPC, sync plugins): their templates copied in full, in order, because they are not in
/// Customize+'s template list. Null for other profiles.
/// </param>
internal sealed record CplusProfileData(
    Guid UniqueId,
    string Name,
    IReadOnlyList<Guid> Templates,
    IReadOnlySet<Guid> DisabledTemplates,
    IReadOnlyList<CplusActorData> Characters,
    bool Enabled,
    int Priority,
    int ProfileType,
    bool IsWriteProtected,
    bool IsTemporary,
    int Source,
    DateTimeOffset CreationDate,
    DateTimeOffset ModifiedDate,
    string FullPath,
    string FolderPath,
    IReadOnlyList<CplusTemplateData>? TemporaryTemplates);
