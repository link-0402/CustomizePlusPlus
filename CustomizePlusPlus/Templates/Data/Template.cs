using CustomizePlusPlus.Api.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CustomizePlusPlus.Templates.Data;

/// <summary> A template as Customize+ holds it (see <see cref="TemplateMirror"/>), or the editor's working copy; Customize+ saves it, Customize++ never does. </summary>
public sealed class Template : IFileSystemValue<Template>
{
    public const int Version = Constants.TemplateVersion;

    public string Name { get; internal set; } = "Template";

    public DateTimeOffset CreationDate { get; internal set; } = DateTime.UtcNow;
    public DateTimeOffset ModifiedDate { get; internal set; } = DateTime.UtcNow;

    public Guid UniqueId { get; internal set; } = Guid.NewGuid();

    public bool IsWriteProtected { get; internal set; }

    /// <summary>
    /// Source of this template. This is changed to User on save unless overriden.
    /// </summary>
    public DataSource Source { get; internal set; } = DataSource.User;

    public string Incognito
        => UniqueId.ToString()[..8];

    public int Index { get; internal set; }

    public DataPath Path { get; } = new();

    public IFileSystemData<Template>? Node { get; set; }

    string IFileSystemValue.DisplayName
        => Name;

    public Dictionary<string, BoneTransform> Bones { get; init; } = new();

    /// <summary> Mirrored templates: the path in Customize+'s template tree ("Folder/Name") as last read, empty for loose templates. </summary>
    internal string CplusPath { get; set; } = string.Empty;

    /// <summary> Mirrored templates: the folder part of <see cref="CplusPath"/>, empty at the root. </summary>
    internal string CplusFolder { get; set; } = string.Empty;

    public Template()
    {
    }

    /// <summary>
    /// Creates a new pseudo template from IPCCharacterProfile bone data
    /// </summary>
    public Template(IPCCharacterProfile profile)
    {
        CreationDate = DateTimeOffset.UtcNow;
        ModifiedDate = DateTimeOffset.UtcNow;

        foreach (var (boneName, ipcBone) in profile.Bones)
        {
            Bones[boneName] = new BoneTransform
            {
                Translation = ipcBone.Translation,
                Rotation = ipcBone.Rotation,
                Scaling = ipcBone.Scaling,
                PropagateTranslation = ipcBone.PropagateTranslation,
                PropagateRotation = ipcBone.PropagateRotation,
                PropagateScale = ipcBone.PropagateScale,
            };
        }
    }

    /// <summary>
    /// Creates a new template based on bone data from another one
    /// </summary>
    public Template(Template original) : this()
    {
        foreach (var kvp in original.Bones)
        {
            if (!kvp.Value.IsEdited()) //do not copy unedited bones
                continue;

            Bones[kvp.Key] = new BoneTransform();
            Bones[kvp.Key].UpdateToMatch(kvp.Value);
        }
    }

    public override string ToString()
    {
        return $"Template '{Name.Incognify()}' with {Bones.Count} bone edits [{UniqueId}]";
    }

    #region Serialization

    public JObject JsonSerialize()
    {
        var ret = new JObject()
        {
            ["Version"] = Version,
            ["UniqueId"] = UniqueId,
            ["CreationDate"] = CreationDate,
            ["ModifiedDate"] = ModifiedDate,
            ["Name"] = Name,
            ["Bones"] = JObject.FromObject(Bones),
            ["IsWriteProtected"] = IsWriteProtected,
            ["Source"] = (int)Source
        };

        return ret;
    }

    #endregion

    string IFileSystemValue.Identifier
        => UniqueId.ToString();
}

