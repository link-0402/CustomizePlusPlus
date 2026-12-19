using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Helpers;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Plugin;
using LinkUi;
using ImGuiCond = Dalamud.Bindings.ImGui.ImGuiCond;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;

namespace CustomizePlusPlus.UI.Windows;

/// <summary>
/// The plugin settings, opened from the main window's header and from Dalamud's plugin installer: Customize++'s own first, then
/// Customize+'s, which it keeps in its own configuration and which are changed there the way its own settings tab does.
/// </summary>
public class SettingsWindow : ToolWindow
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly PluginConfiguration _configuration;
    private readonly CplusBridge _bridge;
    private readonly CplusSettings _cplusSettings;

    /// <param name="host"> Not used here: asking for it makes the container create the host before this window. </param>
    public SettingsWindow(
        LinkUiHost host,
        IDalamudPluginInterface pluginInterface,
        PluginConfiguration configuration,
        CplusBridge bridge,
        CplusSettings cplusSettings)
        : base("Customize++ Settings###CPlusSettings")
    {
        _pluginInterface = pluginInterface;
        _configuration = configuration;
        _bridge = bridge;
        _cplusSettings = cplusSettings;

        Size = new Vector2(560, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints()
        {
            MinimumSize = new Vector2(420, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
    }

    public void Open()
    {
        IsOpen = true;
        BringToFront();
    }

    protected override void DrawContent()
    {
        UiHelpers.SetupCommonSizes();

        DrawInterface();
        DrawAdvancedSettings();

        DrawCplusSettings();
    }

    private static void DrawSection(string title, string? detail = null)
    {
        UiHelpers.DefaultLineSpace();
        Ui.SectionHeader(title, detail);
    }

    #region Interface Settings

    private void DrawInterface()
    {
        DrawSection("Interface");

        DrawOpenWindowAtStart();
        DrawHideWindowInCutscene();
        DrawHideWindowWhenUiHidden();
        DrawHideWindowInGPose();

        UiHelpers.DefaultLineSpace();

        DrawBoneInfluenceColor();

        UiHelpers.DefaultLineSpace();

        if (KeySelector.DoubleModifier("Template Deletion Modifier"u8,
            "A modifier you need to hold while clicking the Delete Template button for it to take effect."u8, 100 * ImGuiHelpers.GlobalScale,
            _configuration.UISettings.DeleteModifier, v => _configuration.UISettings.DeleteModifier = v))
            _configuration.Save();
    }

    private void DrawOpenWindowAtStart()
    {
        var isChecked = _configuration.UISettings.OpenWindowAtStart;

        if (CtrlHelper.CheckboxWithTextAndHelp("##openwindowatstart", "Open Customize++ Window at Game Start",
                "Controls whether main Customize++ window will be opened when you launch the game or not.", ref isChecked))
        {
            _configuration.UISettings.OpenWindowAtStart = isChecked;

            _configuration.Save();
        }
    }

    private void DrawHideWindowInCutscene()
    {
        var isChecked = _configuration.UISettings.HideWindowInCutscene;

        if (CtrlHelper.CheckboxWithTextAndHelp("##hidewindowincutscene", "Hide Plugin Windows in Cutscenes",
                "Controls whether any Customize++ windows are hidden during cutscenes or not.", ref isChecked))
        {
            _pluginInterface.UiBuilder.DisableCutsceneUiHide = !isChecked;
            _configuration.UISettings.HideWindowInCutscene = isChecked;

            _configuration.Save();
        }
    }

    private void DrawHideWindowWhenUiHidden()
    {
        var isChecked = _configuration.UISettings.HideWindowWhenUiHidden;

        if (CtrlHelper.CheckboxWithTextAndHelp("##hidewindowwhenuihidden", "Hide Plugin Windows when UI is Hidden",
                "Controls whether any Customize++ windows are hidden when you manually hide the in-game user interface.", ref isChecked))
        {
            _pluginInterface.UiBuilder.DisableUserUiHide = !isChecked;
            _configuration.UISettings.HideWindowWhenUiHidden = isChecked;
            _configuration.Save();
        }
    }

    private void DrawHideWindowInGPose()
    {
        var isChecked = _configuration.UISettings.HideWindowInGPose;

        if (CtrlHelper.CheckboxWithTextAndHelp("##hidewindowingpose", "Hide Plugin Windows in GPose",
                "Controls whether any Customize++ windows are hidden when you enter GPose.", ref isChecked))
        {
            _pluginInterface.UiBuilder.DisableGposeUiHide = !isChecked;
            _configuration.UISettings.HideWindowInGPose = isChecked;
            _configuration.Save();
        }
    }

    private void DrawBoneInfluenceColor()
    {
        var color = _configuration.EditorConfiguration.BoneInfluenceColor;

        if (Im.Color.Editor("##boneinfluencecolor"u8, ref color, ColorEditorFlags.NoInputs | ColorEditorFlags.AlphaBar | ColorEditorFlags.AlphaPreviewHalf))
        {
            _configuration.EditorConfiguration.BoneInfluenceColor = color;
            _configuration.Save();
        }

        Im.Line.Same();
        LunaStyle.DrawHelpMarkerLabel("Bone Influence Highlight Color",
            "Color of the glow on the area of the character that the hovered or selected bone moves in the template editor. Alpha sets how strong it is at the top of each pulse.");
    }

    #endregion

    #region Advanced Settings
    // Advanced Settings
    private void DrawAdvancedSettings()
    {
        DrawSection("Advanced");

        Im.Line.New();
        CtrlHelper.LabelWithIcon(FontAwesomeIcon.ExclamationTriangle,
            "These are advanced settings. Enable them at your own risk.");
        Im.Line.New();

        DrawEnableRootPositionCheckbox();
        DrawDebugModeCheckbox();
    }

    private void DrawEnableRootPositionCheckbox()
    {
        var isChecked = _configuration.EditorConfiguration.RootPositionEditingEnabled;
        if (CtrlHelper.CheckboxWithTextAndHelp("##rootpos", "Root editing",
                "Enables ability to edit the root bones in Customize++'s editor.", ref isChecked))
        {
            _configuration.EditorConfiguration.RootPositionEditingEnabled = isChecked;
            _configuration.Save();
        }
    }

    private void DrawDebugModeCheckbox()
    {
        var isChecked = _configuration.DebuggingModeEnabled;
        if (CtrlHelper.CheckboxWithTextAndHelp("##debugmode", "Debug mode",
                "Shows Customize++'s state monitoring tab.", ref isChecked))
        {
            _configuration.DebuggingModeEnabled = isChecked;
            _configuration.Save();
        }
    }

    #endregion

    #region Customize+ settings
    // Every setting Customize+'s own settings tab shows, in its order and with its texts; CplusSettings makes its follow-up calls.

    private void DrawCplusSettings()
    {
        DrawSection("Customize+", "its own settings, saved by Customize+");

        if (!_bridge.IsReady)
            Ui.Banner("##cplus-settings-state", Severity.Warning,
                $"Customize+ is not available ({_bridge.State}), so its settings can't be read or changed. Shown are its defaults.");

        using var disabled = Im.Disabled(!_bridge.IsReady);

        DrawCplusPluginEnabled();
        DrawCplusProfileApplication();
        DrawCplusInterface();
        DrawCplusCommands();
        DrawCplusIntegrations();
        DrawCplusAdvanced();
    }

    private void DrawCplusPluginEnabled()
    {
        //Customize+ greys it out while its editor is open; ours previews through that editor
        var editorOpen = ((ICplusEditor)_bridge).ReadEditor() is not { IsActive: false };
        using var disabled = Im.Disabled(editorOpen);
        DrawCplusCheckbox(CplusSetting.PluginEnabled, "Enable Customize+",
            "Globally enables or disables all plugin functionality.");
    }

    private void DrawCplusProfileApplication()
    {
        DrawSection("Customize+: Profile Application");

        DrawCplusCheckbox(CplusSetting.ApplyInCharacterWindow, "Apply Profiles in Character Window",
            "Apply profile for your character in your main character window, if it is set.");
        DrawCplusCheckbox(CplusSetting.ApplyInTryOn, "Apply Profiles in Try-On Window",
            "Apply profile for your character in your try-on, dye preview or glamour plate window, if it is set.");
        DrawCplusCheckbox(CplusSetting.ApplyInCards, "Apply Profiles in Adventurer Cards",
            "Apply appropriate profile for the adventurer card you are currently looking at.");
        DrawCplusCheckbox(CplusSetting.ApplyInInspect, "Apply Profiles in Inspect Window",
            "Apply appropriate profile for the character you are currently inspecting.");
        DrawCplusCheckbox(CplusSetting.ApplyInLobby, "Apply Profiles on Character Select Screen",
            "Apply appropriate profile for the character you have currently selected on character select screen during login.");
    }

    private void DrawCplusInterface()
    {
        DrawSection("Customize+: Interface");

        DrawCplusCheckbox(CplusSetting.OpenWindowAtStart, "Open Customize+ Window at Game Start",
            "Controls whether main Customize+ window will be opened when you launch the game or not.");
        DrawCplusCheckbox(CplusSetting.HideWindowInCutscene, "Hide Customize+ Windows in Cutscenes",
            "Controls whether any Customize+ windows are hidden during cutscenes or not.");
        DrawCplusCheckbox(CplusSetting.HideWindowWhenUiHidden, "Hide Customize+ Windows when UI is Hidden",
            "Controls whether any Customize+ windows are hidden when you manually hide the in-game user interface.");
        DrawCplusCheckbox(CplusSetting.HideWindowInGPose, "Hide Customize+ Windows in GPose",
            "Controls whether any Customize+ windows are hidden when you enter GPose.");

        UiHelpers.DefaultLineSpace();

        DrawCplusCheckbox(CplusSetting.FoldersDefaultOpen, "Open All Folders by Default",
            "Controls whether folders in template and profile lists are open by default or not.");

        UiHelpers.DefaultLineSpace();

        DrawCplusCheckbox(CplusSetting.SetPreviewToCurrentCharacterOnLogin, "Automatically Set Current Character as Editor Preview Character",
            "Controls whether editor character will be automatically set to the current character during login.");

        UiHelpers.DefaultLineSpace();

        KeySelector.DoubleModifier("Template Deletion Modifier##cplusdeletemodifier"u8,
            "A modifier you need to hold while clicking the Delete Template button in Customize+ for it to take effect."u8,
            100 * ImGuiHelpers.GlobalScale, _cplusSettings.Current.DeleteModifier, v => _cplusSettings.SetDeleteModifier(v));
    }

    private void DrawCplusCommands()
    {
        DrawSection("Customize+: Chat Commands");

        DrawCplusCheckbox(CplusSetting.PrintSuccessMessages, "Print Successful Command Execution Messages to Chat",
            "Controls whether successful execution of chat commands will be acknowledged by separate chat message or not.");
    }

    private void DrawCplusIntegrations()
    {
        DrawSection("Customize+: Integrations");

        DrawCplusCheckbox(CplusSetting.PenumbraPcpIntegrationEnabled, "Enable Penumbra PCP integration",
            "Controls whether C+ will add the currently active profile data from an actor to .pcp files upon creation, and construct new profile for said actor upon import.");

        //held as Customize+'s own delete modifier says, as in its window
        var modifier = _cplusSettings.Current.DeleteModifier;
        var active = modifier.IsActive();
        Im.Line.Same();
        if (ImEx.Button("Delete all imported PCP data"u8, default,
            "Deletes all imported PCP data. This action cannot be undone. Any modified PCP templates or profiles will not be deleted."u8, !active))
            _cplusSettings.DeletePcpData();

        if (!active)
            Im.Tooltip.OnHover(HoveredFlags.AllowWhenDisabled, $"\nHold {modifier} while clicking.");
    }

    private void DrawCplusAdvanced()
    {
        DrawSection("Customize+: Advanced");

        Im.Line.New();
        CtrlHelper.LabelWithIcon(FontAwesomeIcon.ExclamationTriangle,
            "These are advanced settings. Enable them at your own risk.");
        Im.Line.New();

        DrawCplusCheckbox(CplusSetting.RootPositionEditingEnabled, "Root editing",
            "Enables ability to edit the root bones in Customize+'s editor.");
        DrawCplusCheckbox(CplusSetting.DebuggingModeEnabled, "Debug mode",
            "Enables debug mode. Requires plugin restart for all features to become properly initialized.");
    }

    private void DrawCplusCheckbox(CplusSetting setting, string text, string help)
    {
        var isChecked = _cplusSettings[setting];
        if (CtrlHelper.CheckboxWithTextAndHelp($"##cplus-{setting}", text, help, ref isChecked))
            _cplusSettings.Set(setting, isChecked);
    }

    #endregion
}
