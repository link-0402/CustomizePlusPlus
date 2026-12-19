using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.Profiles.Enums;
using CustomizePlusPlus.Templates.Data;
using Penumbra.GameData.Actors;

namespace CustomizePlusPlus.Profiles.Data;

/// <summary> A character profile as Customize+ holds it (see <see cref="ProfileMirror"/>); Customize+ saves it, Customize++ never does. </summary>
public sealed class Profile : IFileSystemValue<Profile>
{
    private static int _nextGlobalId;

    private readonly int _localId;

    public List<ActorIdentifier> Characters { get; set; } = new();

    public string Name { get; set; }

    public bool Enabled { get; set; }
    public DateTimeOffset CreationDate { get; set; } = DateTime.UtcNow;
    public DateTimeOffset ModifiedDate { get; set; } = DateTime.UtcNow;

    public Guid UniqueId { get; set; } = Guid.NewGuid();

    public List<Template> Templates { get; init; } = new();
    public HashSet<Guid> DisabledTemplates { get; init; } = new();

    public bool IsWriteProtected { get; internal set; }

    public ProfileType ProfileType { get; set; }

    /// <summary>
    /// Profile priority when there are several profiles affecting same character
    /// </summary>
    public int Priority { get; set; }

    /// <summary>
    /// Source of this profile. This is changed to User on save unless overriden.
    /// </summary>
    public DataSource Source { get; internal set; } = DataSource.User;

    /// <summary>
    /// Tells us if this profile is not persistent (ex. was made via IPC calls) and should have specific treatement like not being shown in UI, etc.
    /// WARNING, TEMPLATES FOR TEMPORARY PROFILES *ARE NOT* STORED IN TemplateManager
    /// </summary>
    public bool IsTemporary => ProfileType == ProfileType.Temporary;

    public string Incognito
        => UniqueId.ToString()[..8];

    public int Index { get; internal set; }

    public DataPath Path { get; } = new();

    public IFileSystemData<Profile>? Node { get; set; }

    /// <summary> Mirrored profiles: the path in Customize+'s profile tree ("Folder/Name") as last read, empty for temporary ones. </summary>
    internal string CplusPath { get; set; } = string.Empty;

    /// <summary> Mirrored profiles: the folder part of <see cref="CplusPath"/>, empty at the root. </summary>
    internal string CplusFolder { get; set; } = string.Empty;

    /// <summary> Mirrored profiles: <see cref="Characters"/> as Customize+ holds them, in the same order. </summary>
    internal IReadOnlyList<CplusActorData> CplusCharacters { get; set; } = [];

    /// <summary>
    /// Mirrored profiles: Customize+'s template ids in its order, including any our template list doesn't have (which
    /// <see cref="Templates"/> leaves out); null for a profile that isn't mirrored.
    /// </summary>
    internal IReadOnlyList<Guid>? CplusTemplateIds { get; set; }

    /// <summary> Mirrored profiles: for each of <see cref="Templates"/>, its index in <see cref="CplusTemplateIds"/>. </summary>
    internal IReadOnlyList<int>? CplusTemplateIndices { get; set; }

    /// <summary> Customize+'s ids of the profile's templates in its order: <see cref="CplusTemplateIds"/>, or ours for a profile that isn't mirrored. </summary>
    internal IReadOnlyList<Guid> LiveTemplateIds
        => CplusTemplateIds ?? Templates.Select(t => t.UniqueId).ToList();

    /// <summary> Customize+'s index of our template at <paramref name="index"/>, which a template we don't have may shift. </summary>
    internal int LiveTemplateIndex(int index)
        => CplusTemplateIndices is { } indices && index >= 0 && index < indices.Count ? indices[index] : index;

    string IFileSystemValue.DisplayName
        => Name;

    public Profile()
    {
        _localId = _nextGlobalId++;
    }

    /// <summary>
    /// Creates a new profile based on data from another one
    /// </summary>
    /// <param name="original"></param>
    public Profile(Profile original) : this()
    {
        Characters = original.Characters.ToList();

        foreach (var template in original.Templates)
        {
            Templates.Add(template);
        }

        foreach (var disabledTemplate in original.DisabledTemplates)
        {
            DisabledTemplates.Add(disabledTemplate);
        }
    }

    public override string ToString()
    {
        return $"Profile '{Name.Incognify()}' on {string.Join(',', Characters.Select(x => x.Incognito(null)))} [{UniqueId}]";
    }

    public string Identifier
        => UniqueId.ToString();
}