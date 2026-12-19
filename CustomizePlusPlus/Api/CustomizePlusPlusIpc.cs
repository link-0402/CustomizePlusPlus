using CustomizePlusPlus.Armatures.Events;
using CustomizePlusPlus.Core.Services;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Services;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Templates.Events;
using Dalamud.Plugin;
using ECommonsLite.EzIpcManager;
using Penumbra.GameData.Actors;

namespace CustomizePlusPlus.Api;

/// <summary>
/// Customize++ IPC.
/// All of the function/event names start with "CustomizePlus." prefix.
/// For example: CustomizePlus.Profile.GetList.
/// While Customize++ is using EzIPC to make it easier to work with IPC,
/// you are not required to use it to interact with the plugin.
/// </summary>
public partial class CustomizePlusPlusIpc : IDisposable
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly Logger _logger;
    private readonly HookingService _hookingService;
    private readonly ProfileManager _profileManager;
    private readonly ActorManager _actorManager;
    private readonly GameObjectService _gameObjectService;
    private readonly CutsceneService _cutsceneService;

    private readonly ArmatureChanged _armatureChangedEvent;
    private readonly TemplateChanged _templateChangedEvent;

    /// <summary>
    /// Shows if IPC failed to initialize or any other unrecoverable fatal error occured.
    /// </summary>
    public bool IPCFailed { get; private set; }

    public CustomizePlusPlusIpc(
        IDalamudPluginInterface pluginInterface,
        Logger logger,
        HookingService hookingService,
        ProfileManager profileManager,
        ActorManager actorManager,
        GameObjectService gameObjectService,
        CutsceneService cutsceneService,
        ArmatureChanged armatureChangedEvent,
        TemplateChanged templateChangedEvent)
    {
        _pluginInterface = pluginInterface;
        _logger = logger;
        _hookingService = hookingService;
        _profileManager = profileManager;
        _actorManager = actorManager;
        _gameObjectService = gameObjectService;
        _cutsceneService = cutsceneService;

        _armatureChangedEvent = armatureChangedEvent;
        _templateChangedEvent = templateChangedEvent;

        EzIPC.Init(this, "CustomizePlus");

        _armatureChangedEvent.Subscribe(OnArmatureChanged, ArmatureChanged.Priority.CustomizePlusPlusIpc);
        _templateChangedEvent.Subscribe(OnTemplateChanged, TemplateChanged.Priority.CustomizePlusPlusIpc);
    }

    public void Dispose()
    {
        _armatureChangedEvent.Unsubscribe(OnArmatureChanged);
        _templateChangedEvent.Unsubscribe(OnTemplateChanged);
    }
}
