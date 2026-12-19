using System.Text;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Core.Services;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Events;
using CustomizePlusPlus.UI.Windows.Controls;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Debug;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Profiles;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Utility;
using ECommonsLite.Schedulers;
using LinkUi;
using ImGui = Dalamud.Bindings.ImGui.ImGui;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;

namespace CustomizePlusPlus.UI.Windows.MainWindow;

public class MainWindow : ToolWindow, IDisposable
{
    private const string KofiUrl = "https://ko-fi.com/luci_xiv";
    private const string DiscordUrl = "https://discord.gg/w5vzsPXsE7";

    private readonly PluginStateBlock _pluginStateBlock;

    private readonly TemplateEditorManager _templateEditorManager;
    private readonly HookingService _hookingService;
    private readonly CplusBridge _bridge;

    private readonly TemplateEditorEvent _templateEditorEvent;

    private readonly MessageService _messageService;
    private readonly SupportLogBuilderService _supportLogBuilderService;

    /// <summary> Every tab in strip order, with its label. The debug tabs show only while their IsVisible is true. </summary>
    private readonly ITab<MainTabType>[] _tabs;
    private readonly string[] _tabLabels;

    /// <summary> The tabs shown this frame and their labels, in the first entries. </summary>
    private readonly ITab<MainTabType>[] _visibleTabs;
    private readonly string[] _visibleLabels;

    private MainTabType _currentTab = MainTabType.Templates;

    /// <summary>
    /// Used to force the main window to switch to specific tab
    /// </summary>
    private MainTabType? _switchToTab = null;

    private Action? _actionAfterTabSwitch = null;

    /// <param name="host"> Not used here: asking for it makes the container create the host before this window. </param>
    public MainWindow(
        LinkUiHost host,
        TemplatesTab templatesTab,
        ProfilesTab profilesTab,
        StateMonitoringTab stateMonitoringTab,
        PluginStateBlock pluginStateBlock,
        TemplateEditorManager templateEditorManager,
        PluginConfiguration configuration,
        HookingService hookingService,
        CplusBridge bridge,
        TemplateEditorEvent templateEditorEvent,
        CPlusChangeLog changeLog,
        SettingsWindow settingsWindow,
        MessageService messageService,
        SupportLogBuilderService supportLogBuilderService
        ) : base("Customize++###CPlusMainWindow")
    {
        _tabs = [templatesTab, profilesTab, stateMonitoringTab];
        _tabLabels = _tabs.Select(tab => Encoding.UTF8.GetString(tab.Label)).ToArray();
        _visibleTabs = new ITab<MainTabType>[_tabs.Length];
        _visibleLabels = new string[_tabs.Length];

        _pluginStateBlock = pluginStateBlock;

        _templateEditorManager = templateEditorManager;
        _hookingService = hookingService;
        _bridge = bridge;

        _templateEditorEvent = templateEditorEvent;

        _templateEditorEvent.Subscribe(OnTemplateEditorEvent, TemplateEditorEvent.Priority.MainWindow);

        _messageService = messageService;
        _supportLogBuilderService = supportLogBuilderService;

        Subtitle = VersionHelper.Version;

        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.Heart, "♥ Support me on Ko-fi", () => OpenLink(KofiUrl)));
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.Comments, "Join the Discord", () => OpenLink(DiscordUrl)));
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.BookBookmark, "View changelog", () => changeLog.Changelog.ForceOpen = true));
        HeaderActions.Add(new HeaderAction(FontAwesomeIcon.Cog, "Settings", settingsWindow.Toggle, () => settingsWindow.IsOpen));

        SizeConstraints = new WindowSizeConstraints()
        {
            MinimumSize = new Vector2(700, 675),
            MaximumSize = Im.Viewport.Main.Size,
        };

        IsOpen = configuration.UISettings.OpenWindowAtStart;

        //override some Dalamud window settings
        AllowClickthrough = true;
        AllowPinning = true;
    }

    public void Dispose()
    {
        _templateEditorEvent.Unsubscribe(OnTemplateEditorEvent);
    }

    protected override void OnPreDraw()
    {
        //before the header draws, so its close button follows the editor state this frame
        LockWindowClosureIfNeeded();
    }

    protected override void DrawContent()
    {
        //the lists and the editor are Customize+'s: nothing to show or change while it isn't bound
        var disabled = _hookingService.RenderHookFailed || !_bridge.IsReady;

        if (_switchToTab != null)
        {
            _currentTab = _switchToTab.Value;
            _switchToTab = null;
        }

        var tabCount = CollectVisibleTabs();
        var tabIndex = IndexOfCurrentTab(tabCount);

        using (Im.Disabled(disabled))
        {
            Ui.TabStrip("##cplusMainTabs", _visibleLabels.AsSpan(0, tabCount), ref tabIndex);
            _currentTab = _visibleTabs[tabIndex].Identifier;
        }

        //outside the disabled scope, so a hook failure or a missing Customize+ isn't greyed out
        _pluginStateBlock.Draw();

        using (Im.Disabled(disabled))
        {
            //each tab in its own id scope, as the tab bar gave it, so the two panel layouts don't share ids
            using (var id = Im.Id.Push((int)_currentTab))
                _visibleTabs[tabIndex].DrawContent();

            if (_actionAfterTabSwitch != null)
            {
                _actionAfterTabSwitch();
                _actionAfterTabSwitch = null;
            }
        }
    }

    protected override void DrawExtraOptions()
    {
        if (ImGui.Selectable("Copy support info"))
        {
            var text = _supportLogBuilderService.BuildSupportLog();
            Im.Clipboard.Set(text);
            _messageService.NotificationMessage($"Copied Support Info to Clipboard.", NotificationType.Success, false);
        }
    }

    /// <summary> Fills the visible tab arrays and returns how many tabs show. Templates and Profiles always do. </summary>
    private int CollectVisibleTabs()
    {
        var count = 0;
        for (var i = 0; i < _tabs.Length; i++)
        {
            if (!_tabs[i].IsVisible)
                continue;

            _visibleTabs[count] = _tabs[i];
            _visibleLabels[count] = _tabLabels[i];
            count++;
        }

        return count;
    }

    /// <summary> The strip index of the current tab; the first tab when the current one is hidden (debug mode turned off). </summary>
    private int IndexOfCurrentTab(int tabCount)
    {
        for (var i = 0; i < tabCount; i++)
        {
            if (_visibleTabs[i].Identifier.Equals(_currentTab))
                return i;
        }

        return 0;
    }

    private void OpenLink(string url)
    {
        try
        {
            Util.OpenLink(url);
        }
        catch
        {
            _messageService.NotificationMessage($"Unable to open url {url}.", NotificationType.Error, false);
        }
    }

    private void LockWindowClosureIfNeeded()
    {
        if (_templateEditorManager.IsEditorActive)
        {
            ShowCloseButton = false;
            RespectCloseHotkey = false;
        }
        else
        {
            ShowCloseButton = true;
            RespectCloseHotkey = true;
        }
    }

    private void OnTemplateEditorEvent(in TemplateEditorEvent.Arguments args)
    {
        var (type, template) = args;
        if (type != TemplateEditorEvent.Type.EditorEnableRequested)
            return;

        if (template == null)
            return;

        if (!template.IsWriteProtected && !_templateEditorManager.IsEditorActive)
        {
            new TickScheduler(() =>
            {
                _switchToTab = MainTabType.Templates;

                //To make sure the tab has switched, ugly but imgui is shit and I don't trust it.
                _actionAfterTabSwitch = () => { _templateEditorEvent.Invoke(new TemplateEditorEvent.Arguments(TemplateEditorEvent.Type.EditorEnableRequestedStage2, template)); };
            });
        }
    }
}

public enum MainTabType
{
    None = -1,
    Templates = 1,
    Profiles = 2,
    StateMonitoring = 4,
}
