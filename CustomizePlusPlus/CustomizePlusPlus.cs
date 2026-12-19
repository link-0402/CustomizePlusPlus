using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Core.Services;
using Dalamud.Plugin;
using ECommonsLite;
using Penumbra.GameData.Actors;

namespace CustomizePlusPlus;

public sealed class CustomizePlusPlus : IDalamudPlugin
{
    private readonly ServiceManager _services;

    public static readonly MainLogger Logger = new("CustomizePlusPlus"); //for loggin in static classes/methods
    public static MessageService Messager { get; private set; } = null!;

    public CustomizePlusPlus(IDalamudPluginInterface pluginInterface)
    {
        try
        {
            ECommonsLiteMain.Init(pluginInterface, this);

            _services = ServiceManagerBuilder.CreateProvider(pluginInterface, Logger);
            Messager = _services.GetService<MessageService>();
            foreach (var _ in _services.GetServicesImplementing<IHookService>())
                ;
            _ = _services.GetService<ImSharpDalamudContext>();
            _services.EnsureRequiredServices();

            _services.GetService<PluginConfiguration>(); //initialize early

            _services.GetService<ActorManager>(); //needs to be initialized early for config to be read properly

            _services.GetService<UserNotifierService>();
            _services.GetService<CPlusWindowSystem>();
            _services.GetService<CommandService>();
            _services.GetService<HookingService>(); //the editor's pose capture hook; no service at startup needs it, so created here

            //the mirrors and their trees exist (the windows pulled them in) before the bridge finds Customize+ the first time
            _services.GetService<TemplateFileSystem>();
            _services.GetService<ProfileFileSystem>();
            _services.GetService<CplusBridge>().Start();

            Logger.Information($"Customize++ {VersionHelper.Version} ({ThisAssembly.Git.Commit}+{ThisAssembly.Git.Sha}) [FantasiaPlus] started");

            if (!VersionHelper.IsTrustedBuild(pluginInterface)) //for the love of god don't be an asshole and never delete this.
                Logger.Fatal($"This is not a trusted build of Customize++. This build is installed from: {VersionHelper.GetInstallationSource(pluginInterface)}. Internal name: ({pluginInterface.Manifest.InternalName})");
        }
        catch (Exception ex)
        {
            Logger.Error($"Error instantiating plugin: {ex}");

            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _services?.Dispose();

        ECommonsLiteMain.Dispose();
    }
}