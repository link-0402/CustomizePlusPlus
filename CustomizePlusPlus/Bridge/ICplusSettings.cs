using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Bridge;

/// <summary> Customize+'s own on/off settings, every one its settings tab shows (upstream SettingsTab, git 44d2541). </summary>
public enum CplusSetting
{
    PluginEnabled,
    ApplyInCharacterWindow,
    ApplyInTryOn,
    ApplyInCards,
    ApplyInInspect,
    ApplyInLobby,
    OpenWindowAtStart,
    HideWindowInCutscene,
    HideWindowWhenUiHidden,
    HideWindowInGPose,
    FoldersDefaultOpen,
    SetPreviewToCurrentCharacterOnLogin,
    PrintSuccessMessages,
    PenumbraPcpIntegrationEnabled,
    RootPositionEditingEnabled,
    DebuggingModeEnabled,
}

/// <summary> Customize+'s settings as last read: <see cref="CplusSetting"/>s and its template deletion modifier. </summary>
public sealed record CplusSettingsData(IReadOnlyDictionary<CplusSetting, bool> Values, DoubleModifier DeleteModifier)
{
    /// <summary> Customize+'s defaults (its PluginConfiguration), shown while it can't be read. </summary>
    public static readonly CplusSettingsData Defaults = new(new Dictionary<CplusSetting, bool>
    {
        [CplusSetting.PluginEnabled]                       = true,
        [CplusSetting.ApplyInCharacterWindow]              = true,
        [CplusSetting.ApplyInTryOn]                        = true,
        [CplusSetting.ApplyInCards]                        = true,
        [CplusSetting.ApplyInInspect]                      = true,
        [CplusSetting.ApplyInLobby]                        = true,
        [CplusSetting.OpenWindowAtStart]                   = false,
        [CplusSetting.HideWindowInCutscene]                = true,
        [CplusSetting.HideWindowWhenUiHidden]              = true,
        [CplusSetting.HideWindowInGPose]                   = false,
        [CplusSetting.FoldersDefaultOpen]                  = true,
        [CplusSetting.SetPreviewToCurrentCharacterOnLogin] = false,
        [CplusSetting.PrintSuccessMessages]                = true,
        [CplusSetting.PenumbraPcpIntegrationEnabled]       = true,
        [CplusSetting.RootPositionEditingEnabled]          = false,
        [CplusSetting.DebuggingModeEnabled]                = false,
    }, new DoubleModifier(ModifierHotkey.Control, ModifierHotkey.Shift));

    public bool this[CplusSetting setting]
        => Values.TryGetValue(setting, out var value) ? value : Defaults.Values[setting];
}

/// <summary>
/// Customize+'s settings, read and changed on its live configuration the way its own settings tab does: every change makes the
/// tab's follow-up calls (hooks, armature rebinds, PCP, UI hide flags) and saves Customize+'s configuration. Implemented by
/// <see cref="CplusBridge"/>; every call does nothing and fails while it isn't ready.
/// </summary>
internal interface ICplusSettings
{
    /// <summary> Null while the bridge isn't ready or the read threw. </summary>
    CplusSettingsData? ReadSettings();

    bool SetSetting(CplusSetting setting, bool value);

    bool SetDeleteModifier(DoubleModifier modifier);

    /// <summary> Customize+'s PcpService.DeletePCPData: every profile and template imported from a PCP file and not changed since. </summary>
    bool DeletePcpData();
}

/// <summary> Where each <see cref="CplusSetting"/> sits in Customize+'s PluginConfiguration. </summary>
internal static class CplusSettingMembers
{
    /// <summary> The settings section holding the setting (null: the configuration itself) and its property. </summary>
    public static (CplusMember? Section, CplusMember Property) Of(CplusSetting setting)
        => setting switch
        {
            CplusSetting.PluginEnabled                       => (null, M.CfgPluginEnabled),
            CplusSetting.ApplyInCharacterWindow              => (M.CfgApplicationSettings, M.AppInCharacterWindow),
            CplusSetting.ApplyInTryOn                        => (M.CfgApplicationSettings, M.AppInTryOn),
            CplusSetting.ApplyInCards                        => (M.CfgApplicationSettings, M.AppInCards),
            CplusSetting.ApplyInInspect                      => (M.CfgApplicationSettings, M.AppInInspect),
            CplusSetting.ApplyInLobby                        => (M.CfgApplicationSettings, M.AppInLobby),
            CplusSetting.OpenWindowAtStart                   => (M.CfgUiSettings, M.UiOpenWindowAtStart),
            CplusSetting.HideWindowInCutscene                => (M.CfgUiSettings, M.UiHideWindowInCutscene),
            CplusSetting.HideWindowWhenUiHidden              => (M.CfgUiSettings, M.UiHideWindowWhenUiHidden),
            CplusSetting.HideWindowInGPose                   => (M.CfgUiSettings, M.UiHideWindowInGPose),
            CplusSetting.FoldersDefaultOpen                  => (M.CfgUiSettings, M.UiFoldersDefaultOpen),
            CplusSetting.SetPreviewToCurrentCharacterOnLogin => (M.CfgEditorSettings, M.EdcSetPreviewOnLogin),
            CplusSetting.PrintSuccessMessages                => (M.CfgCommandSettings, M.CmdPrintSuccessMessages),
            CplusSetting.PenumbraPcpIntegrationEnabled       => (M.CfgIntegrationSettings, M.IntPcpEnabled),
            CplusSetting.RootPositionEditingEnabled          => (M.CfgEditorSettings, M.EdcRootPositionEditing),
            CplusSetting.DebuggingModeEnabled                => (null, M.CfgDebuggingModeEnabled),
            _                                                => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
        };

    /// <summary> The profile application rules: after a change Customize+'s settings tab rebinds every armature. </summary>
    public static bool IsApplicationRule(CplusSetting setting)
        => setting is CplusSetting.ApplyInCharacterWindow or CplusSetting.ApplyInTryOn or CplusSetting.ApplyInCards
            or CplusSetting.ApplyInInspect or CplusSetting.ApplyInLobby;

    /// <summary> The UI hide flag Customize+'s settings tab sets on its UiBuilder (to the inverse) before storing the setting, or null. </summary>
    public static CplusMember? UiHideFlag(CplusSetting setting)
        => setting switch
        {
            CplusSetting.HideWindowInCutscene   => M.UbDisableCutsceneUiHide,
            CplusSetting.HideWindowWhenUiHidden => M.UbDisableUserUiHide,
            CplusSetting.HideWindowInGPose      => M.UbDisableGposeUiHide,
            _                                   => null,
        };
}
