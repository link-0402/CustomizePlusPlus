using CustomizePlusPlus.Api;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Core.Services;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;
using LinkUi;

namespace CustomizePlusPlus.UI.Windows.Controls;

public class PluginStateBlock
{
    private readonly BoneEditorPanel _boneEditorPanel;
    private readonly PluginConfiguration _configuration;
    private readonly GameStateService _gameStateService;
    private readonly HookingService _hookingService;
    private readonly CustomizePlusPlusIpc _ipcService;
    private readonly PcpService _pcpService;

    public PluginStateBlock(
        BoneEditorPanel boneEditorPanel,
        PluginConfiguration configuration,
        GameStateService gameStateService,
        HookingService hookingService,
        CustomizePlusPlusIpc ipcService,
        PcpService pcpService)
    {
        _boneEditorPanel = boneEditorPanel;
        _configuration = configuration;
        _gameStateService = gameStateService;
        _hookingService = hookingService;
        _ipcService = ipcService;
        _pcpService = pcpService;
    }

    /// <summary> Draws the plugin's most important state message as a full-width banner, or nothing when all is well. </summary>
    public void Draw()
    {
        var severity = PluginStateSeverity.Normal;
        string? message = null;
        string? hoverInfo = null;

        if (_hookingService.RenderHookFailed || _hookingService.MovementHookFailed)
        {
            severity = PluginStateSeverity.Error;
            message = "Detected failure in game hooks. Customize++ disabled.";
        }
        else if (!_configuration.PluginEnabled)
        {
            severity = PluginStateSeverity.Warning;
            message = "Plugin is disabled, template bone editing is not available.";
        }
        else if (_boneEditorPanel.IsEditorActive)
        {
            if (!_boneEditorPanel.IsCharacterFound)
            {
                severity = PluginStateSeverity.Error;
                message = "Your character isn't loaded, so the editor has nothing to preview.";
            }
            else
            {
                if (_boneEditorPanel.HasChanges)
                    severity = PluginStateSeverity.Warning;

                message = $"Editor is active.{(_boneEditorPanel.HasChanges ? " You have unsaved changes, finish template bone editing to open save/revert dialog." : string.Empty)}";
            }
        }
        else if (_gameStateService.GameInPosingMode())
        {
            severity = PluginStateSeverity.Warning;
            message = "GPose active. Compatibility with posing tools is limited.";
        }
        else if (_ipcService.IPCFailed) //this is a low priority error
        {
            severity = PluginStateSeverity.Error;
            message = "Detected failure in IPC. Integrations with other plugins will not function.";
        }
        else if (_pcpService.IsEnabled && !_pcpService.IsPenumbraAvailable)
        {
            severity = PluginStateSeverity.Error;
            message = "Unable to connect to Penumbra. PCP integration will not function.";
        }
        else if (VersionHelper.IsTesting)
        {
            severity = PluginStateSeverity.Warning;
            message = "You are running testing version of Customize++, hover for more information.";
            hoverInfo = "This is a testing build of Customize++. Some features like integration with other plugins might not function correctly.";
        }

        if (message == null)
            return;

        Ui.Banner("##cplus-plugin-state", ToBannerSeverity(severity), message);
        if (hoverInfo != null)
            Ui.Tooltip(hoverInfo);
    }

    private static Severity ToBannerSeverity(PluginStateSeverity severity)
        => severity switch
        {
            PluginStateSeverity.Warning => Severity.Warning,
            PluginStateSeverity.Error => Severity.Error,
            _ => Severity.Info,
        };

    private enum PluginStateSeverity
    {
        Normal,
        Warning,
        Error
    }
}
