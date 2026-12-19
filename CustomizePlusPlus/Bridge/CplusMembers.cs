namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Every Customize+ type and member the bridge touches, in one table. <see cref="CplusBinder"/> binds all of it or nothing:
/// a Customize+ update that renames or changes any of these makes the bridge refuse to start and list what changed.
/// Names and signatures are upstream Customize+ 2.2.1.3 (source: git 44d2541, checked against the installed DLL).
/// </summary>
internal static class CplusMembers
{
    // Assemblies inside Customize+'s load context
    public const string CplusAssembly    = "CustomizePlus";
    public const string LunaAssembly     = "Luna";
    public const string GameDataAssembly = "Penumbra.GameData";
    public const string StringAssembly   = "Penumbra.String";
    public const string ECommonsAssembly = "ECommonsLite";
    public const string DalamudAssembly  = "Dalamud";

    // Types
    public const string PluginType            = "CustomizePlus.CustomizePlus";
    public const string ECommonsMainType      = "ECommonsLite.ECommonsLiteMain";
    public const string ServiceManagerType    = "Luna.ServiceManager";
    public const string TemplateManagerType   = "CustomizePlus.Templates.TemplateManager";
    public const string ProfileManagerType    = "CustomizePlus.Profiles.ProfileManager";
    public const string EditorManagerType     = "CustomizePlus.Templates.TemplateEditorManager";
    public const string TemplateFileSystemType = "CustomizePlus.Templates.TemplateFileSystem";
    public const string ProfileFileSystemType = "CustomizePlus.Profiles.ProfileFileSystem";
    public const string TemplateType          = "CustomizePlus.Templates.Data.Template";
    public const string ProfileType           = "CustomizePlus.Profiles.Data.Profile";
    public const string BoneTransformType     = "CustomizePlus.Core.Data.BoneTransform";
    public const string DataSourceType        = "CustomizePlus.Core.Data.DataSource";
    public const string ProfileTypeType       = "CustomizePlus.Profiles.Enums.ProfileType";
    public const string TemplateChangedType   = "CustomizePlus.Templates.Events.TemplateChanged";
    public const string ProfileChangedType    = "CustomizePlus.Profiles.Events.ProfileChanged";
    public const string DataPathType          = "Luna.DataPath";
    public const string FileSystemNodeType    = "Luna.IFileSystemNode";
    public const string FileSystemFolderType  = "Luna.IFileSystemFolder";
    public const string BaseFileSystemType    = "Luna.BaseFileSystem";
    public const string FileSystemChangedType = "Luna.FileSystemChanged";
    public const string ActorIdentifierType   = "Penumbra.GameData.Actors.ActorIdentifier";
    public const string ActorManagerType      = "Penumbra.GameData.Actors.ActorManager";
    public const string IdentifierTypeType    = "Penumbra.GameData.Enums.IdentifierType";
    public const string ObjectIndexType       = "Penumbra.GameData.Structs.ObjectIndex";
    public const string NpcIdType             = "Penumbra.GameData.Structs.NpcId";
    public const string ByteStringType        = "Penumbra.String.ByteString";
    public const string ObjectKindType        = "Dalamud.Game.ClientState.Objects.Enums.ObjectKind";
    public const string ConfigurationType     = "CustomizePlus.Configuration.Data.PluginConfiguration";
    public const string HookingServiceType    = "CustomizePlus.Core.Services.HookingService";
    public const string ArmatureManagerType   = "CustomizePlus.Armatures.Services.ArmatureManager";
    public const string PcpServiceType        = "CustomizePlus.Core.Services.PcpService";
    public const string UiBuilderType         = "Dalamud.Interface.IUiBuilder";
    public const string DoubleModifierType    = "Luna.DoubleModifier";
    public const string ModifierHotkeyType    = "Luna.ModifierHotkey";
    public const string VirtualKeyType        = "Dalamud.Game.ClientState.Keys.VirtualKey";

    private const string UiSettingsType          = ConfigurationType + "+UISettingsEntries";
    private const string EditorSettingsType      = ConfigurationType + "+EditorConfigurationEntries";
    private const string CommandSettingsType     = ConfigurationType + "+CommandSettingsEntries";
    private const string ApplicationSettingsType = ConfigurationType + "+ProfileApplicationSettingsEntries";
    private const string IntegrationSettingsType = ConfigurationType + "+IntegrationSettingsEntries";

    private const string TemplateChangedArgs   = TemplateChangedType + "+Arguments";
    private const string ProfileChangedArgs    = ProfileChangedType + "+Arguments";
    private const string FileSystemChangedArgs = FileSystemChangedType + "+Arguments";

    private const string Bool  = "System.Boolean";
    private const string Int   = "System.Int32";
    private const string UShort = "System.UInt16";
    private const string UInt  = "System.UInt32";
    private const string Str   = "System.String";
    private const string Id    = "System.Guid";
    private const string Void  = "System.Void";
    private const string Obj   = "System.Object";
    private const string Date  = "System.DateTimeOffset";
    private const string Vec3  = "System.Numerics.Vector3";
    private const string Bones = "System.Collections.Generic.Dictionary<System.String," + BoneTransformType + ">";

    // Reaching the live plugin (CplusLocator)
    public static readonly CplusMember ECommonsInstance        = StaticField(ECommonsAssembly, ECommonsMainType, "Instance", "Dalamud.Plugin.IDalamudPlugin");
    public static readonly CplusMember PluginServices          = Field(CplusAssembly, PluginType, "_services", ServiceManagerType);
    public static readonly CplusMember ServiceManagerProvider  = Property(LunaAssembly, ServiceManagerType, "Provider", "Microsoft.Extensions.DependencyInjection.ServiceProvider");

    // Services resolved from the provider
    public static readonly CplusMember TemplateManager    = Type(CplusAssembly, TemplateManagerType);
    public static readonly CplusMember ProfileManager     = Type(CplusAssembly, ProfileManagerType);
    public static readonly CplusMember EditorManager      = Type(CplusAssembly, EditorManagerType);
    public static readonly CplusMember TemplateFileSystem = Type(CplusAssembly, TemplateFileSystemType);
    public static readonly CplusMember ProfileFileSystem  = Type(CplusAssembly, ProfileFileSystemType);
    public static readonly CplusMember TemplateChanged    = Type(CplusAssembly, TemplateChangedType);
    public static readonly CplusMember ProfileChanged     = Type(CplusAssembly, ProfileChangedType);
    public static readonly CplusMember ActorManager       = Type(GameDataAssembly, ActorManagerType);

    // TemplateManager
    public static readonly CplusMember TmTemplates           = Property(CplusAssembly, TemplateManagerType, "Templates", $"System.Collections.Generic.IReadOnlyList<{TemplateType}>");
    public static readonly CplusMember TmGetTemplate         = Method(CplusAssembly, TemplateManagerType, "GetTemplate", TemplateType, Id);
    public static readonly CplusMember TmCreateWithBones     = Method(CplusAssembly, TemplateManagerType, "Create", TemplateType, Str, Bones, Bool);
    public static readonly CplusMember TmCreate              = Method(CplusAssembly, TemplateManagerType, "Create", TemplateType, Str, Bool);
    public static readonly CplusMember TmClone               = Method(CplusAssembly, TemplateManagerType, "Clone", TemplateType, TemplateType, Str, Bool);
    public static readonly CplusMember TmRename              = Method(CplusAssembly, TemplateManagerType, "Rename", Void, TemplateType, Str);
    public static readonly CplusMember TmDelete              = Method(CplusAssembly, TemplateManagerType, "Delete", Void, TemplateType);
    public static readonly CplusMember TmSetWriteProtection  = Method(CplusAssembly, TemplateManagerType, "SetWriteProtection", Void, TemplateType, Bool);
    public static readonly CplusMember TmModifyBoneTransform = Method(CplusAssembly, TemplateManagerType, "ModifyBoneTransform", Bool, TemplateType, Str, BoneTransformType);
    public static readonly CplusMember TmSetSource           = Method(CplusAssembly, TemplateManagerType, "SetSource", Void, TemplateType, DataSourceType); //internal
    //sets the target's bones to the source's and saves; ModifyBoneTransform alone changes memory only
    public static readonly CplusMember TmApplyBoneChangesAndSave = Method(CplusAssembly, TemplateManagerType, "ApplyBoneChangesAndSave", Void, TemplateType, TemplateType);

    // ProfileManager
    public static readonly CplusMember PmProfiles                    = Field(CplusAssembly, ProfileManagerType, "Profiles", $"System.Collections.Generic.List<{ProfileType}>");
    public static readonly CplusMember PmDefaultProfile              = Property(CplusAssembly, ProfileManagerType, "DefaultProfile", ProfileType);
    public static readonly CplusMember PmDefaultLocalPlayerProfile   = Property(CplusAssembly, ProfileManagerType, "DefaultLocalPlayerProfile", ProfileType);
    public static readonly CplusMember PmCreate                      = Method(CplusAssembly, ProfileManagerType, "Create", ProfileType, Str, Bool);
    public static readonly CplusMember PmClone                       = Method(CplusAssembly, ProfileManagerType, "Clone", ProfileType, ProfileType, Str, Bool);
    public static readonly CplusMember PmRename                      = Method(CplusAssembly, ProfileManagerType, "Rename", Void, ProfileType, Str);
    public static readonly CplusMember PmDelete                      = Method(CplusAssembly, ProfileManagerType, "Delete", Void, ProfileType);
    public static readonly CplusMember PmSetEnabled                  = Method(CplusAssembly, ProfileManagerType, "SetEnabled", Void, ProfileType, Bool, Bool);
    public static readonly CplusMember PmSetPriority                 = Method(CplusAssembly, ProfileManagerType, "SetPriority", Void, ProfileType, Int);
    public static readonly CplusMember PmSetWriteProtection          = Method(CplusAssembly, ProfileManagerType, "SetWriteProtection", Void, ProfileType, Bool);
    public static readonly CplusMember PmAddCharacter                = Method(CplusAssembly, ProfileManagerType, "AddCharacter", Bool, ProfileType, ActorIdentifierType);
    public static readonly CplusMember PmDeleteCharacter             = Method(CplusAssembly, ProfileManagerType, "DeleteCharacter", Bool, ProfileType, ActorIdentifierType);
    public static readonly CplusMember PmAddTemplate                 = Method(CplusAssembly, ProfileManagerType, "AddTemplate", Void, ProfileType, TemplateType);
    public static readonly CplusMember PmChangeTemplate              = Method(CplusAssembly, ProfileManagerType, "ChangeTemplate", Void, ProfileType, Int, TemplateType);
    public static readonly CplusMember PmDeleteTemplate              = Method(CplusAssembly, ProfileManagerType, "DeleteTemplate", Void, ProfileType, Int);
    public static readonly CplusMember PmMoveTemplate                = Method(CplusAssembly, ProfileManagerType, "MoveTemplate", Void, ProfileType, Int, Int);
    public static readonly CplusMember PmToggleTemplate              = Method(CplusAssembly, ProfileManagerType, "ToggleTemplate", Void, ProfileType, Int);
    public static readonly CplusMember PmEnableTemplate              = Method(CplusAssembly, ProfileManagerType, "EnableTemplate", Bool, ProfileType, Id);
    public static readonly CplusMember PmDisableTemplate             = Method(CplusAssembly, ProfileManagerType, "DisableTemplate", Bool, ProfileType, Id);
    public static readonly CplusMember PmSetDefaultProfile           = Method(CplusAssembly, ProfileManagerType, "SetDefaultProfile", Void, ProfileType);
    public static readonly CplusMember PmSetDefaultLocalPlayerProfile = Method(CplusAssembly, ProfileManagerType, "SetDefaultLocalPlayerProfile", Void, ProfileType);
    public static readonly CplusMember PmSetSource                   = Method(CplusAssembly, ProfileManagerType, "SetSource", Void, ProfileType, DataSourceType); //internal

    // TemplateEditorManager
    public static readonly CplusMember EdIsEditorActive              = Property(CplusAssembly, EditorManagerType, "IsEditorActive", Bool);
    public static readonly CplusMember EdIsEditorPaused              = Property(CplusAssembly, EditorManagerType, "IsEditorPaused", Bool);
    public static readonly CplusMember EdHasChanges                  = Property(CplusAssembly, EditorManagerType, "HasChanges", Bool);
    public static readonly CplusMember EdIsCharacterFound            = Property(CplusAssembly, EditorManagerType, "IsCharacterFound", Bool);
    public static readonly CplusMember EdCurrentlyEditedTemplate     = Property(CplusAssembly, EditorManagerType, "CurrentlyEditedTemplate", TemplateType);
    public static readonly CplusMember EdCurrentlyEditedTemplateId   = Property(CplusAssembly, EditorManagerType, "CurrentlyEditedTemplateId", Id);
    public static readonly CplusMember EdEditorProfile               = Property(CplusAssembly, EditorManagerType, "EditorProfile", ProfileType);
    public static readonly CplusMember EdCharacter                   = Property(CplusAssembly, EditorManagerType, "Character", ActorIdentifierType);
    public static readonly CplusMember EdEnableEditor                = Method(CplusAssembly, EditorManagerType, "EnableEditor", Bool, TemplateType); //internal
    public static readonly CplusMember EdDisableEditor               = Method(CplusAssembly, EditorManagerType, "DisableEditor", Bool); //internal
    public static readonly CplusMember EdChangeEditorCharacter       = Method(CplusAssembly, EditorManagerType, "ChangeEditorCharacter", Bool, ActorIdentifierType);
    public static readonly CplusMember EdModifyBoneTransform         = Method(CplusAssembly, EditorManagerType, "ModifyBoneTransform", Bool, Str, BoneTransformType);
    public static readonly CplusMember EdSaveChangesAndDisableEditor = Method(CplusAssembly, EditorManagerType, "SaveChangesAndDisableEditor", Void, Bool);

    // Template
    public static readonly CplusMember TemplateNew              = Constructor(CplusAssembly, TemplateType); //a loose template, for its bone dictionary
    public static readonly CplusMember TemplateUniqueId         = Property(CplusAssembly, TemplateType, "UniqueId", Id);
    public static readonly CplusMember TemplateName             = Property(CplusAssembly, TemplateType, "Name", Str);
    public static readonly CplusMember TemplateIsWriteProtected = Property(CplusAssembly, TemplateType, "IsWriteProtected", Bool);
    public static readonly CplusMember TemplateSource           = Property(CplusAssembly, TemplateType, "Source", DataSourceType);
    public static readonly CplusMember TemplateCreationDate     = Property(CplusAssembly, TemplateType, "CreationDate", Date);
    public static readonly CplusMember TemplateModifiedDate     = Property(CplusAssembly, TemplateType, "ModifiedDate", Date);
    public static readonly CplusMember TemplateBones            = Property(CplusAssembly, TemplateType, "Bones", Bones);
    public static readonly CplusMember TemplatePath             = Property(CplusAssembly, TemplateType, "Path", DataPathType);
    public static readonly CplusMember TemplateNode             = Property(CplusAssembly, TemplateType, "Node", $"Luna.IFileSystemData<{TemplateType}>");

    // Profile
    public static readonly CplusMember ProfileUniqueId          = Property(CplusAssembly, ProfileType, "UniqueId", Id);
    public static readonly CplusMember ProfileName              = Property(CplusAssembly, ProfileType, "Name", Str);
    public static readonly CplusMember ProfileEnabled           = Property(CplusAssembly, ProfileType, "Enabled", Bool);
    public static readonly CplusMember ProfilePriority          = Property(CplusAssembly, ProfileType, "Priority", Int);
    public static readonly CplusMember ProfileProfileType       = Property(CplusAssembly, ProfileType, "ProfileType", ProfileTypeType);
    public static readonly CplusMember ProfileIsWriteProtected  = Property(CplusAssembly, ProfileType, "IsWriteProtected", Bool);
    public static readonly CplusMember ProfileIsTemporary       = Property(CplusAssembly, ProfileType, "IsTemporary", Bool);
    public static readonly CplusMember ProfileSource            = Property(CplusAssembly, ProfileType, "Source", DataSourceType);
    public static readonly CplusMember ProfileCreationDate      = Property(CplusAssembly, ProfileType, "CreationDate", Date);
    public static readonly CplusMember ProfileModifiedDate      = Property(CplusAssembly, ProfileType, "ModifiedDate", Date);
    public static readonly CplusMember ProfileTemplates         = Property(CplusAssembly, ProfileType, "Templates", $"System.Collections.Generic.List<{TemplateType}>");
    public static readonly CplusMember ProfileDisabledTemplates = Property(CplusAssembly, ProfileType, "DisabledTemplates", "System.Collections.Generic.HashSet<System.Guid>");
    public static readonly CplusMember ProfileCharacters        = Property(CplusAssembly, ProfileType, "Characters", $"System.Collections.Generic.List<{ActorIdentifierType}>");
    public static readonly CplusMember ProfilePath              = Property(CplusAssembly, ProfileType, "Path", DataPathType);
    public static readonly CplusMember ProfileNode              = Property(CplusAssembly, ProfileType, "Node", $"Luna.IFileSystemData<{ProfileType}>");

    // BoneTransform
    public static readonly CplusMember BoneNew                     = Constructor(CplusAssembly, BoneTransformType);
    public static readonly CplusMember BoneTranslation             = Property(CplusAssembly, BoneTransformType, "Translation", Vec3, writable: true);
    public static readonly CplusMember BoneRotation                = Property(CplusAssembly, BoneTransformType, "Rotation", Vec3, writable: true);
    public static readonly CplusMember BoneScaling                 = Property(CplusAssembly, BoneTransformType, "Scaling", Vec3, writable: true);
    public static readonly CplusMember BoneChildScaling            = Property(CplusAssembly, BoneTransformType, "ChildScaling", Vec3, writable: true);
    public static readonly CplusMember BonePropagateTranslation    = Field(CplusAssembly, BoneTransformType, "PropagateTranslation", Bool, writable: true);
    public static readonly CplusMember BonePropagateRotation       = Field(CplusAssembly, BoneTransformType, "PropagateRotation", Bool, writable: true);
    public static readonly CplusMember BonePropagateScale          = Field(CplusAssembly, BoneTransformType, "PropagateScale", Bool, writable: true);
    public static readonly CplusMember BoneChildScalingIndependent = Field(CplusAssembly, BoneTransformType, "ChildScalingIndependent", Bool, writable: true);

    // Events (Luna EventBase<Arguments, Priority>)
    public static readonly CplusMember TcSubscribe     = Method(CplusAssembly, TemplateChangedType, "Subscribe", Void, $"Luna.InAction<{TemplateChangedArgs}>", TemplateChangedType + "+Priority");
    public static readonly CplusMember TcUnsubscribe   = Method(CplusAssembly, TemplateChangedType, "Unsubscribe", Void, $"Luna.InAction<{TemplateChangedArgs}>");
    public static readonly CplusMember TcArgsType      = Property(CplusAssembly, TemplateChangedArgs, "Type", TemplateChangedType + "+Type");
    public static readonly CplusMember TcArgsTemplate  = Property(CplusAssembly, TemplateChangedArgs, "Template", TemplateType);
    public static readonly CplusMember TcArgsData      = Property(CplusAssembly, TemplateChangedArgs, "Data", Obj);
    public static readonly CplusMember PcSubscribe     = Method(CplusAssembly, ProfileChangedType, "Subscribe", Void, $"Luna.InAction<{ProfileChangedArgs}>", ProfileChangedType + "+Priority");
    public static readonly CplusMember PcUnsubscribe   = Method(CplusAssembly, ProfileChangedType, "Unsubscribe", Void, $"Luna.InAction<{ProfileChangedArgs}>");
    public static readonly CplusMember PcArgsType      = Property(CplusAssembly, ProfileChangedArgs, "Type", ProfileChangedType + "+Type");
    public static readonly CplusMember PcArgsProfile   = Property(CplusAssembly, ProfileChangedArgs, "Profile", ProfileType);
    public static readonly CplusMember PcArgsData      = Property(CplusAssembly, ProfileChangedArgs, "Data", Obj);

    // Folder trees (Luna file systems): an item's node is Template.Node / Profile.Node, its folder the node's parent
    public static readonly CplusMember DataPathCurrentPath = Field(LunaAssembly, DataPathType, "CurrentPath", Str);
    public static readonly CplusMember DataPathFolder      = Field(LunaAssembly, DataPathType, "Folder", Str);
    public static readonly CplusMember DataPathSortName    = Field(LunaAssembly, DataPathType, "SortName", Str);
    public static readonly CplusMember NodeFullPath        = Property(LunaAssembly, FileSystemNodeType, "FullPath", Str);
    public static readonly CplusMember NodeParent          = Property(LunaAssembly, FileSystemNodeType, "Parent", FileSystemFolderType);
    public static readonly CplusMember NodeIsRoot          = Property(LunaAssembly, FileSystemNodeType, "IsRoot", Bool);
    public static readonly CplusMember TfsRenameAndMove    = Method(CplusAssembly, TemplateFileSystemType, "RenameAndMove", Void, FileSystemNodeType, Str);
    public static readonly CplusMember PfsRenameAndMove    = Method(CplusAssembly, ProfileFileSystemType, "RenameAndMove", Void, FileSystemNodeType, Str);
    //moves and renames in Customize+'s trees raise no TemplateChanged/ProfileChanged, only the file system's own event
    public static readonly CplusMember FsChanged           = Field(LunaAssembly, BaseFileSystemType, "Changed", FileSystemChangedType);
    public static readonly CplusMember FscSubscribe        = Method(LunaAssembly, FileSystemChangedType, "Subscribe", Void, $"Luna.InAction<{FileSystemChangedArgs}>", UInt);
    public static readonly CplusMember FscUnsubscribe      = Method(LunaAssembly, FileSystemChangedType, "Unsubscribe", Void, $"Luna.InAction<{FileSystemChangedArgs}>");
    public static readonly CplusMember FscArgsType         = Property(LunaAssembly, FileSystemChangedArgs, "Type", "Luna.FileSystemChangeType");

    // ActorIdentifier <-> fields. The ushort at offset 2 is HomeWorld, Index or Retainer depending on Type; Index reads it for all.
    public static readonly CplusMember ActorType           = Field(GameDataAssembly, ActorIdentifierType, "Type", IdentifierTypeType);
    public static readonly CplusMember ActorKind           = Field(GameDataAssembly, ActorIdentifierType, "Kind", ObjectKindType);
    public static readonly CplusMember ActorIndex          = Field(GameDataAssembly, ActorIdentifierType, "Index", ObjectIndexType);
    public static readonly CplusMember ActorDataId         = Field(GameDataAssembly, ActorIdentifierType, "DataId", NpcIdType);
    public static readonly CplusMember ActorPlayerName     = Field(GameDataAssembly, ActorIdentifierType, "PlayerName", ByteStringType);
    public static readonly CplusMember ActorIsValid        = Property(GameDataAssembly, ActorIdentifierType, "IsValid", Bool);
    public static readonly CplusMember ActorCreatePermanent = Method(GameDataAssembly, ActorIdentifierType, "CreatePermanent", ActorIdentifierType); //owns its name, as Customize+ keeps it
    public static readonly CplusMember ObjectIndexValue    = Field(GameDataAssembly, ObjectIndexType, "Index", UShort);
    public static readonly CplusMember NpcIdValue          = Field(GameDataAssembly, NpcIdType, "Id", UInt);
    public static readonly CplusMember NpcIdNew            = Constructor(GameDataAssembly, NpcIdType, UInt);
    public static readonly CplusMember ByteStringToString  = Method(StringAssembly, ByteStringType, "ToString", Str);
    public static readonly CplusMember ByteStringFromString = StaticMethod(StringAssembly, ByteStringType, "FromStringUnsafe", ByteStringType, Str, "System.Nullable<System.Boolean>");
    public static readonly CplusMember AmCreateIndividual  = Method(GameDataAssembly, ActorManagerType, "CreateIndividual", ActorIdentifierType,
        IdentifierTypeType, ByteStringType, UShort, ObjectKindType, NpcIdType);
    public static readonly CplusMember AmGetCurrentPlayer  = Method(GameDataAssembly, ActorManagerType, "GetCurrentPlayer", ActorIdentifierType);

    // Customize+'s settings, as its settings tab (SettingsTab) shows them, and the calls that tab makes after a change
    public static readonly CplusMember Configuration      = Type(CplusAssembly, ConfigurationType);
    public static readonly CplusMember HookingService     = Type(CplusAssembly, HookingServiceType);
    public static readonly CplusMember ArmatureManager    = Type(CplusAssembly, ArmatureManagerType);
    public static readonly CplusMember PcpService         = Type(CplusAssembly, PcpServiceType);
    public static readonly CplusMember UiBuilder          = Type(DalamudAssembly, UiBuilderType); //Customize+'s own, from its provider
    public static readonly CplusMember CfgPluginEnabled        = Property(CplusAssembly, ConfigurationType, "PluginEnabled", Bool, writable: true);
    public static readonly CplusMember CfgDebuggingModeEnabled = Property(CplusAssembly, ConfigurationType, "DebuggingModeEnabled", Bool, writable: true);
    public static readonly CplusMember CfgUiSettings           = Property(CplusAssembly, ConfigurationType, "UISettings", UiSettingsType);
    public static readonly CplusMember CfgEditorSettings       = Property(CplusAssembly, ConfigurationType, "EditorConfiguration", EditorSettingsType);
    public static readonly CplusMember CfgCommandSettings      = Property(CplusAssembly, ConfigurationType, "CommandSettings", CommandSettingsType);
    public static readonly CplusMember CfgApplicationSettings  = Property(CplusAssembly, ConfigurationType, "ProfileApplicationSettings", ApplicationSettingsType);
    public static readonly CplusMember CfgIntegrationSettings  = Property(CplusAssembly, ConfigurationType, "IntegrationSettings", IntegrationSettingsType);
    public static readonly CplusMember CfgSave                 = Method(CplusAssembly, ConfigurationType, "Save", Void);
    public static readonly CplusMember UiOpenWindowAtStart      = Property(CplusAssembly, UiSettingsType, "OpenWindowAtStart", Bool, writable: true);
    public static readonly CplusMember UiHideWindowInCutscene   = Property(CplusAssembly, UiSettingsType, "HideWindowInCutscene", Bool, writable: true);
    public static readonly CplusMember UiHideWindowWhenUiHidden = Property(CplusAssembly, UiSettingsType, "HideWindowWhenUiHidden", Bool, writable: true);
    public static readonly CplusMember UiHideWindowInGPose      = Property(CplusAssembly, UiSettingsType, "HideWindowInGPose", Bool, writable: true);
    public static readonly CplusMember UiFoldersDefaultOpen     = Property(CplusAssembly, UiSettingsType, "FoldersDefaultOpen", Bool, writable: true);
    public static readonly CplusMember UiDeleteModifier         = Property(CplusAssembly, UiSettingsType, "DeleteModifier", DoubleModifierType, writable: true);
    public static readonly CplusMember EdcSetPreviewOnLogin     = Property(CplusAssembly, EditorSettingsType, "SetPreviewToCurrentCharacterOnLogin", Bool, writable: true);
    public static readonly CplusMember EdcRootPositionEditing   = Property(CplusAssembly, EditorSettingsType, "RootPositionEditingEnabled", Bool, writable: true);
    public static readonly CplusMember CmdPrintSuccessMessages  = Property(CplusAssembly, CommandSettingsType, "PrintSuccessMessages", Bool, writable: true);
    public static readonly CplusMember AppInCharacterWindow     = Property(CplusAssembly, ApplicationSettingsType, "ApplyInCharacterWindow", Bool, writable: true);
    public static readonly CplusMember AppInTryOn               = Property(CplusAssembly, ApplicationSettingsType, "ApplyInTryOn", Bool, writable: true);
    public static readonly CplusMember AppInCards               = Property(CplusAssembly, ApplicationSettingsType, "ApplyInCards", Bool, writable: true);
    public static readonly CplusMember AppInInspect             = Property(CplusAssembly, ApplicationSettingsType, "ApplyInInspect", Bool, writable: true);
    public static readonly CplusMember AppInLobby               = Property(CplusAssembly, ApplicationSettingsType, "ApplyInLobby", Bool, writable: true);
    public static readonly CplusMember IntPcpEnabled            = Property(CplusAssembly, IntegrationSettingsType, "PenumbraPCPIntegrationEnabled", Bool, writable: true);
    public static readonly CplusMember HkReloadHooks            = Method(CplusAssembly, HookingServiceType, "ReloadHooks", Void);
    public static readonly CplusMember AmRebindAllArmatures     = Method(CplusAssembly, ArmatureManagerType, "RebindAllArmatures", Void);
    public static readonly CplusMember PcpSetEnabled            = Method(CplusAssembly, PcpServiceType, "SetEnabled", Void, Bool);
    public static readonly CplusMember PcpDeleteData            = Method(CplusAssembly, PcpServiceType, "DeletePCPData", Void);
    public static readonly CplusMember UbDisableCutsceneUiHide  = Property(DalamudAssembly, UiBuilderType, "DisableCutsceneUiHide", Bool, writable: true);
    public static readonly CplusMember UbDisableUserUiHide      = Property(DalamudAssembly, UiBuilderType, "DisableUserUiHide", Bool, writable: true);
    public static readonly CplusMember UbDisableGposeUiHide     = Property(DalamudAssembly, UiBuilderType, "DisableGposeUiHide", Bool, writable: true);
    //Customize+'s copy of Luna: its DoubleModifier is not ours, so it is taken apart into Dalamud's VirtualKeys and built again
    public static readonly CplusMember DoubleModifierNew        = Constructor(LunaAssembly, DoubleModifierType, ModifierHotkeyType, ModifierHotkeyType);
    public static readonly CplusMember DoubleModifierFirst      = Property(LunaAssembly, DoubleModifierType, "Modifier1", ModifierHotkeyType);
    public static readonly CplusMember DoubleModifierSecond     = Property(LunaAssembly, DoubleModifierType, "Modifier2", ModifierHotkeyType);
    public static readonly CplusMember ModifierHotkeyNew        = Constructor(LunaAssembly, ModifierHotkeyType, VirtualKeyType);
    public static readonly CplusMember ModifierHotkeyKey        = Field(LunaAssembly, ModifierHotkeyType, "Modifier", VirtualKeyType);

    /// <summary> The whole table, as bound by <see cref="CplusBinder"/>. </summary>
    public static readonly IReadOnlyList<CplusMember> All =
    [
        ECommonsInstance, PluginServices, ServiceManagerProvider,
        TemplateManager, ProfileManager, EditorManager, TemplateFileSystem, ProfileFileSystem, TemplateChanged, ProfileChanged, ActorManager,
        TmTemplates, TmGetTemplate, TmCreateWithBones, TmCreate, TmClone, TmRename, TmDelete, TmSetWriteProtection, TmModifyBoneTransform, TmSetSource,
        TmApplyBoneChangesAndSave,
        PmProfiles, PmDefaultProfile, PmDefaultLocalPlayerProfile, PmCreate, PmClone, PmRename, PmDelete, PmSetEnabled, PmSetPriority,
        PmSetWriteProtection, PmAddCharacter, PmDeleteCharacter, PmAddTemplate, PmChangeTemplate, PmDeleteTemplate, PmMoveTemplate,
        PmToggleTemplate, PmEnableTemplate, PmDisableTemplate, PmSetDefaultProfile, PmSetDefaultLocalPlayerProfile, PmSetSource,
        EdIsEditorActive, EdIsEditorPaused, EdHasChanges, EdIsCharacterFound, EdCurrentlyEditedTemplate, EdCurrentlyEditedTemplateId,
        EdEditorProfile, EdCharacter, EdEnableEditor, EdDisableEditor, EdChangeEditorCharacter, EdModifyBoneTransform, EdSaveChangesAndDisableEditor,
        TemplateNew, TemplateUniqueId, TemplateName, TemplateIsWriteProtected, TemplateSource, TemplateCreationDate, TemplateModifiedDate, TemplateBones,
        TemplatePath, TemplateNode,
        ProfileUniqueId, ProfileName, ProfileEnabled, ProfilePriority, ProfileProfileType, ProfileIsWriteProtected, ProfileIsTemporary,
        ProfileSource, ProfileCreationDate, ProfileModifiedDate, ProfileTemplates, ProfileDisabledTemplates, ProfileCharacters, ProfilePath,
        ProfileNode,
        BoneNew, BoneTranslation, BoneRotation, BoneScaling, BoneChildScaling, BonePropagateTranslation, BonePropagateRotation,
        BonePropagateScale, BoneChildScalingIndependent,
        TcSubscribe, TcUnsubscribe, TcArgsType, TcArgsTemplate, TcArgsData, PcSubscribe, PcUnsubscribe, PcArgsType, PcArgsProfile, PcArgsData,
        DataPathCurrentPath, DataPathFolder, DataPathSortName, NodeFullPath, NodeParent, NodeIsRoot, TfsRenameAndMove, PfsRenameAndMove,
        FsChanged, FscSubscribe, FscUnsubscribe, FscArgsType,
        ActorType, ActorKind, ActorIndex, ActorDataId, ActorPlayerName, ActorIsValid, ActorCreatePermanent, ObjectIndexValue, NpcIdValue, NpcIdNew,
        ByteStringToString, ByteStringFromString, AmCreateIndividual, AmGetCurrentPlayer,
        Configuration, HookingService, ArmatureManager, PcpService, UiBuilder,
        CfgPluginEnabled, CfgDebuggingModeEnabled, CfgUiSettings, CfgEditorSettings, CfgCommandSettings, CfgApplicationSettings,
        CfgIntegrationSettings, CfgSave,
        UiOpenWindowAtStart, UiHideWindowInCutscene, UiHideWindowWhenUiHidden, UiHideWindowInGPose, UiFoldersDefaultOpen, UiDeleteModifier,
        EdcSetPreviewOnLogin, EdcRootPositionEditing, CmdPrintSuccessMessages,
        AppInCharacterWindow, AppInTryOn, AppInCards, AppInInspect, AppInLobby, IntPcpEnabled,
        HkReloadHooks, AmRebindAllArmatures, PcpSetEnabled, PcpDeleteData,
        UbDisableCutsceneUiHide, UbDisableUserUiHide, UbDisableGposeUiHide,
        DoubleModifierNew, DoubleModifierFirst, DoubleModifierSecond, ModifierHotkeyNew, ModifierHotkeyKey,
    ];

    private static CplusMember Type(string assembly, string type)
        => new(assembly, type, CplusMemberKind.Type);

    private static CplusMember Field(string assembly, string type, string name, string valueType, bool writable = false)
        => new(assembly, type, CplusMemberKind.Field, name, valueType, Writable: writable);

    private static CplusMember StaticField(string assembly, string type, string name, string valueType)
        => new(assembly, type, CplusMemberKind.Field, name, valueType, IsStatic: true);

    private static CplusMember Property(string assembly, string type, string name, string valueType, bool writable = false)
        => new(assembly, type, CplusMemberKind.Property, name, valueType, Writable: writable);

    private static CplusMember Method(string assembly, string type, string name, string returnType, params string[] parameters)
        => new(assembly, type, CplusMemberKind.Method, name, returnType, parameters);

    private static CplusMember StaticMethod(string assembly, string type, string name, string returnType, params string[] parameters)
        => new(assembly, type, CplusMemberKind.Method, name, returnType, parameters, IsStatic: true);

    private static CplusMember Constructor(string assembly, string type, params string[] parameters)
        => new(assembly, type, CplusMemberKind.Constructor, Parameters: parameters);
}
