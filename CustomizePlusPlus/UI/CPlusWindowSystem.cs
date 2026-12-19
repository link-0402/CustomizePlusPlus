using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.UI.Windows;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using CustomizePlusPlus.UI.Windows.MainWindow;
using Dalamud.Interface;
using LinkUi;
using DalamudWindowSystem = Dalamud.Interface.Windowing.WindowSystem;

namespace CustomizePlusPlus.UI;

/// <summary>
/// All of Customize++'s windows, drawn through the LinkUi host so they get its style. Luna's window system can't be
/// used for that: it hooks <c>UiBuilder.Draw</c> itself.
/// </summary>
public class CPlusWindowSystem : IDisposable, IUiService
{
    private readonly IUiBuilder _uiBuilder;
    private readonly LinkUiHost _host;
    private readonly MainWindow _mainWindow;
    private readonly SettingsWindow _settingsWindow;
    private readonly DalamudWindowSystem _windowSystem = new("Customize++");

    public CPlusWindowSystem(
        LinkUiHost host,
        IUiBuilder uiBuilder,
        MainWindow mainWindow,
        SettingsWindow settingsWindow,
        CPlusChangeLog changelog,
        PopupSystem popupSystem,
        BoneGizmoOverlay boneGizmoOverlay,
        BoneGizmoToolbar boneGizmoToolbar,
        PluginConfiguration configuration)
    {
        _uiBuilder = uiBuilder;
        _host = host;
        _mainWindow = mainWindow;
        _settingsWindow = settingsWindow;

        _windowSystem.AddWindow(mainWindow);
        _windowSystem.AddWindow(settingsWindow);
        _windowSystem.AddWindow(changelog.Changelog);
        _windowSystem.AddWindow(popupSystem);
        _windowSystem.AddWindow(boneGizmoOverlay);
        _windowSystem.AddWindow(boneGizmoToolbar);
        _host.Draw += Draw;
        _uiBuilder.OpenMainUi += _mainWindow.Toggle;
        _uiBuilder.OpenConfigUi += _settingsWindow.Open;

        _uiBuilder.DisableGposeUiHide = !configuration.UISettings.HideWindowInGPose; //seems to be broken as of 2024/10/18
        _uiBuilder.DisableCutsceneUiHide = !configuration.UISettings.HideWindowInCutscene;
        _uiBuilder.DisableUserUiHide = !configuration.UISettings.HideWindowWhenUiHidden;
    }

    public void Dispose()
    {
        _uiBuilder.OpenMainUi -= _mainWindow.Toggle;
        _uiBuilder.OpenConfigUi -= _settingsWindow.Open;
        _host.Draw -= Draw;
        _windowSystem.RemoveAllWindows();
    }

    /// <summary> Draws only once ImSharp is set up, as Luna's window system does: most windows draw with ImSharp. </summary>
    private void Draw()
    {
        if (!ImSharpConfiguration.IsInitialized)
            return;

        _windowSystem.Draw();
    }
}
