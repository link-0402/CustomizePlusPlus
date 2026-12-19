using CustomizePlusPlus.Anamnesis;
using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Events;
using CustomizePlusPlus.Core.Services;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Services;
using CustomizePlusPlus.Interop.Ipc;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Events;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Events;
using CustomizePlusPlus.UI;
using CustomizePlusPlus.UI.Windows;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using CustomizePlusPlus.UI.Windows.Controls;
using CustomizePlusPlus.UI.Windows.MainWindow;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Debug;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Profiles;
using CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LinkUi;
using Microsoft.Extensions.DependencyInjection;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Interop;
using Penumbra.GameData.Structs;

namespace CustomizePlusPlus.Core;

public static class ServiceManagerBuilder
{
    public static ServiceManager CreateProvider(IDalamudPluginInterface pi, Logger logger)
    {
        var services = new ServiceManager(logger, "Customize++")
            .AddExistingService(logger)
            .AddCore()
            .AddEvents()
            .AddArmatureServices()
            .AddUI()
            .AddGameDataServices()
            .AddTemplateServices()
            .AddProfileServices()
            .AddGameServices()
            .AddInterop()
            .AddConfigServices()
            .AddDataLoaders();

        services.AddDalamudServices(pi);

        services.AddIServices(typeof(EquipItem).Assembly);
        services.AddIServices(typeof(CustomizePlusPlus).Assembly);
        services.AddIServices(typeof(CutsceneService).Assembly);
        services.AddIServices(typeof(MessageService).Assembly);

        services.BuildProvider();

        return services;
    }

    private static ServiceManager AddArmatureServices(this ServiceManager services)
    {
        services
            .AddSingleton<PreviewSkeleton>() //read-only: Customize+ applies every template
            .AddSingleton<RenderedPoseSnapshot>()
            .AddSingleton<CapturePointProbe>(); //debug only
        return services;
    }

    private static ServiceManager AddUI(this ServiceManager services)
    {
        services
            // Every ToolWindow takes the host as a constructor parameter: ToolWindow's constructor throws without it,
            // and being created first, the host is disposed after the windows.
            .AddSingleton(p => new LinkUiHost(p.GetRequiredService<IDalamudPluginInterface>(), p.GetRequiredService<IPluginLog>(),
                new LinkUiOptions(Colors.Accent, FontAwesomeIcon.UserEdit)))
            .AddSingleton<TemplateCombo>()
            .AddSingleton<PluginStateBlock>()
            .AddSingleton<ActorAssignmentUi>()
            .AddSingleton<SettingsWindow>()
            // template
            .AddSingleton<TemplatesTab>()
            // .AddSingleton<TemplateFileSystemSelector>()
            .AddSingleton<TemplatePanel>()
            .AddSingleton<BoneEditorPanel>()
            // /template
            // profile
            .AddSingleton<ProfilesTab>()
            //.AddSingleton<ProfileFileSystemSelector>()
            .AddSingleton<ProfilePanel>()
            // /profile
            // messages
            .AddSingleton<MessageService>()
            .AddSingleton<MessagesTab>()
            // /messages
            //
            .AddSingleton<StateMonitoringTab>()
            //
            .AddSingleton<PopupSystem>()
            .AddSingleton<CPlusChangeLog>()
            .AddSingleton<CPlusWindowSystem>()
            .AddSingleton<MainWindow>()
            .AddSingleton<BoneGizmoOverlay>()
            .AddSingleton<BoneGizmoToolbar>()
            .AddSingleton<EditorBoneFocus>()
            .AddSingleton<EditorUndoHotkeys>()
            .AddSingleton<BoneInfluenceRenderer>();

        return services;
    }

    private static ServiceManager AddEvents(this ServiceManager services)
    {
        services
            .AddSingleton<ProfileChanged>()
            .AddSingleton<TemplateChanged>()
            .AddSingleton<ReloadEvent>();

        return services;
    }

    private static ServiceManager AddCore(this ServiceManager services)
    {
        services
            .AddSingleton<HookingService>()
            .AddSingleton<ChatService>()
            .AddSingleton<CommandService>()
            .AddSingleton<SaveService>()
            .AddSingleton<FilenameService>()
            .AddSingleton<FrameworkManager>()
            .AddSingleton<SupportLogBuilderService>()
            .AddSingleton<UserNotifierService>();

        return services;
    }

    // might be scuffed, not sure
    private static ServiceManager AddInterop(this ServiceManager services)
    {
        services
            .AddSingleton<PenumbraIpcHandler>(); //for the bone influence glow

        return services;
    }

    private static ServiceManager AddDataLoaders(this ServiceManager services)
    {
        services
            .AddSingleton<PoseFileBoneLoader>();

        return services;
    }

    private static ServiceManager AddConfigServices(this ServiceManager services)
    {
        services
            .AddSingleton<PluginConfiguration>();

        return services;
    }

    private static ServiceManager AddGameServices(this ServiceManager services)
    {
        services
            .AddSingleton<GameObjectService>();

        return services;
    }

    private static ServiceManager AddProfileServices(this ServiceManager services)
    {
        services
            .AddSingleton<ProfileManager>()
            .AddSingleton<ProfileFileSystem>()
            .AddSingleton<TemplateEditorManager>();

        return services;
    }

    private static ServiceManager AddTemplateServices(this ServiceManager services)
    {
        services
            .AddSingleton<CplusBridge>() //Customize+ holds the templates and profiles; both managers mirror it
            .AddSingleton<CplusSettings>()
            .AddSingleton<TemplateManager>()
            .AddSingleton<TemplateFileSystem>()
            .AddSingleton<TemplateEditorManager>();

        return services;
    }

    private static ServiceManager AddGameDataServices(this ServiceManager services)
    {
        services
            .AddSingleton<ActorManager>()
            .AddSingleton<CutsceneService>()
            .AddSingleton(p => new CutsceneResolver(idx => p.GetRequiredService<CutsceneService>().GetParentIndex(idx)))
            .AddSingleton<ActorObjectManager>();

        return services;
    }
}