using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Every write Customize++ makes to Customize+'s templates and profiles, by UniqueId. <see cref="CplusBridge"/> calls Customize+'s
/// own method on its live object; Customize+ saves and raises its events, which update our mirrors. All fail (false, null)
/// while the bridge is not ready, when the id names nothing, or when Customize+ throws.
/// </summary>
internal interface ICplusWrites
{
    /// <summary> TemplateManager.Create; with <paramref name="handlePath"/> a "Folder/Name" puts it in that folder. The new id. </summary>
    Guid? CreateTemplate(string name, IReadOnlyDictionary<string, BoneTransform>? bones, bool handlePath);

    Guid? CloneTemplate(Guid source, string name, bool handlePath);

    bool RenameTemplate(Guid template, string name);

    bool DeleteTemplate(Guid template);

    bool SetTemplateWriteProtection(Guid template, bool value);

    /// <summary> Make the template's bones exactly <paramref name="bones"/> and save (TemplateManager.ApplyBoneChangesAndSave). </summary>
    bool SetTemplateBones(Guid template, IReadOnlyDictionary<string, BoneTransform> bones);

    bool SetTemplateSource(Guid template, DataSource source);

    /// <summary>
    /// Customize+'s file system RenameAndMove on the item's tree node, or on its ancestor <paramref name="levelsUp"/> levels up
    /// (a folder holding it), to <paramref name="newPath"/>.
    /// </summary>
    bool MoveInTree(bool isProfile, Guid item, int levelsUp, string newPath);

    Guid? CreateProfile(string name, bool handlePath);

    Guid? CloneProfile(Guid source, string name, bool handlePath);

    bool RenameProfile(Guid profile, string name);

    bool DeleteProfile(Guid profile);

    bool SetProfileEnabled(Guid profile, bool value, bool force);

    bool SetProfilePriority(Guid profile, int value);

    bool SetProfileWriteProtection(Guid profile, bool value);

    /// <summary> ProfileManager.AddCharacter; false also when Customize+ refuses (invalid, already there). </summary>
    bool AddProfileCharacter(Guid profile, CplusActorData actor);

    bool DeleteProfileCharacter(Guid profile, CplusActorData actor);

    bool AddProfileTemplate(Guid profile, Guid template);

    // The writes by index name the template expected in the slot (Customize+'s index, see Profile.CplusTemplateIds): they are
    // refused when the slot holds another, so a list that changed under our UI can't change the wrong template.

    bool ChangeProfileTemplate(Guid profile, int index, Guid expected, Guid template);

    bool DeleteProfileTemplate(Guid profile, int index, Guid expected);

    bool MoveProfileTemplate(Guid profile, int fromIndex, Guid expected, int toIndex);

    bool ToggleProfileTemplate(Guid profile, int index, Guid expected);

    bool EnableProfileTemplate(Guid profile, Guid template);

    bool DisableProfileTemplate(Guid profile, Guid template);

    /// <summary> Null clears the default. </summary>
    bool SetDefaultProfile(Guid? profile);

    bool SetDefaultLocalPlayerProfile(Guid? profile);

    bool SetProfileSource(Guid profile, DataSource source);
}
