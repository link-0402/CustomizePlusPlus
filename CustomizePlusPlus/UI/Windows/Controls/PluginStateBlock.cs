using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Core.Services;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;
using LinkUi;

namespace CustomizePlusPlus.UI.Windows.Controls;

public class PluginStateBlock
{
    private readonly BoneEditorPanel _boneEditorPanel;
    private readonly PluginConfiguration _configuration;
    private readonly HookingService _hookingService;
    private readonly CplusBridge _bridge;
    private readonly CplusSettings _cplusSettings;

    //the untested Customize+ version noted this session: shown for the rest of it, then never again for that version
    private string? _untestedNoteVersion;

    public PluginStateBlock(
        BoneEditorPanel boneEditorPanel,
        PluginConfiguration configuration,
        HookingService hookingService,
        CplusBridge bridge,
        CplusSettings cplusSettings)
    {
        _boneEditorPanel = boneEditorPanel;
        _configuration = configuration;
        _hookingService = hookingService;
        _bridge = bridge;
        _cplusSettings = cplusSettings;
    }

    /// <summary> Draws the plugin's most important state message as a full-width banner, or nothing when all is well. </summary>
    public void Draw()
    {
        var severity = PluginStateSeverity.Normal;
        string? message = null;
        string? hoverInfo = null;

        if (_bridge.State != CplusBridgeState.Ready)
        {
            (severity, message, hoverInfo) = BridgeMessage();
        }
        else if (_hookingService.RenderHookFailed)
        {
            severity = PluginStateSeverity.Error;
            message = "Detected failure in game hooks. Customize++ disabled.";
        }
        else if (!_cplusSettings[CplusSetting.PluginEnabled])
        {
            severity = PluginStateSeverity.Warning;
            message = "Customize+ is disabled in its settings: it applies no profile, and template bone editing is not available.";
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
        else if (UntestedVersionNote() is { } note)
        {
            severity = PluginStateSeverity.Normal;
            message = note;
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

    private (PluginStateSeverity, string, string?) BridgeMessage()
        => _bridge.State switch
        {
            CplusBridgeState.NotLoaded => (PluginStateSeverity.Error, "Customize+ is not installed or not enabled. Customize++ needs it.", _bridge.FailureReason),
            CplusBridgeState.Loading   => (PluginStateSeverity.Normal, "Waiting for Customize+ to finish loading...", _bridge.FailureReason),
            _ => (PluginStateSeverity.Error,
                $"This version of Customize+ is not supported: {_bridge.FailureReason} Customize++ needs an update. What changed:\n"
              + string.Join("\n", _bridge.MissingMembers), null),
        };

    //once per Customize+ version other than the tested one
    private string? UntestedVersionNote()
    {
        if (_bridge.IsTestedVersion || _bridge.Version?.ToString() is not { } version)
            return null;

        if (_untestedNoteVersion != version)
        {
            if (_configuration.UISettings.NotedCplusVersion == version)
                return null;

            _untestedNoteVersion = version;
            _configuration.UISettings.NotedCplusVersion = version;
            _configuration.Save();
        }

        return $"Customize+ {version} is running; this Customize++ was tested with {CplusLocator.TestedVersion}. Everything it needs is there, but if something misbehaves, say which Customize+ version you have.";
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
