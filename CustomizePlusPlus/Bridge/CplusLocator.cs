using System.Reflection;
using System.Runtime.Loader;
using Dalamud.Plugin;

namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Finds the running Customize+ next to us: the load context holding its assembly, then
/// <c>ECommonsLiteMain.Instance</c> (the live plugin) -> private <c>_services</c> (Luna ServiceManager) -> <c>Provider</c>.
/// Measured in game on 2.2.1.3. Call <see cref="Locate"/> again after Customize+ loads, unloads or updates.
/// </summary>
/// <remarks>
/// Customize+ sets the instance and builds its provider early in its constructor, which runs on a worker thread
/// (LoadSync false) long before it has finished starting, so nothing is reached until Dalamud reports it loaded.
/// </remarks>
internal sealed class CplusLocator
{
    /// <summary> The Customize+ version the bridge was written and tested against. Others bind if their members match. </summary>
    public static readonly Version TestedVersion = new(2, 2, 1, 3);

    private readonly Func<IEnumerable<AssemblyLoadContext>> _contexts;
    private readonly AssemblyLoadContext? _ownContext;
    private readonly Func<bool> _isLoaded;

    //per Locate: the located context's assemblies by simple name, so lookups don't rescan it
    private readonly Dictionary<string, Assembly> _assemblies = [];

    /// <summary> In game: searches every load context, once Dalamud reports Customize+ loaded. </summary>
    public CplusLocator(IDalamudPluginInterface pluginInterface)
        : this(() => AssemblyLoadContext.All, AssemblyLoadContext.GetLoadContext(typeof(CplusLocator).Assembly),
            () => IsCustomizePlusLoaded(pluginInterface))
    { }

    /// <param name="contexts"> The load contexts to search. </param>
    /// <param name="ownContext"> Skipped while searching: ours, which may hold an assembly of the same name. </param>
    /// <param name="isLoaded"> Checked first; while false, nothing is searched. Null: always true. </param>
    internal CplusLocator(Func<IEnumerable<AssemblyLoadContext>> contexts, AssemblyLoadContext? ownContext, Func<bool>? isLoaded = null)
    {
        _contexts   = contexts;
        _ownContext = ownContext;
        _isLoaded   = isLoaded ?? (() => true);
    }

    /// <summary> Whether the last <see cref="Locate"/> reached Customize+'s service provider. </summary>
    public bool IsLocated
        => Provider != null;

    /// <summary> Customize+'s load context; set whenever its assembly was found, even if a later step failed. </summary>
    public AssemblyLoadContext? Context { get; private set; }

    public Assembly? Assembly { get; private set; }

    public Version? Version
        => Assembly?.GetName().Version;

    public bool IsTestedVersion
        => Version == TestedVersion;

    /// <summary> The live <c>CustomizePlus.CustomizePlus</c> plugin object. </summary>
    public object? Plugin { get; private set; }

    public IServiceProvider? Provider { get; private set; }

    /// <summary>
    /// Why the last <see cref="Locate"/> failed, or why a later <see cref="GetService(string, string)"/> did; null after a
    /// successful Locate or <see cref="Reset"/>.
    /// </summary>
    public string? FailureReason { get; private set; }

    public void Reset()
    {
        Context       = null;
        Assembly      = null;
        Plugin        = null;
        Provider      = null;
        FailureReason = null;
        _assemblies.Clear();
    }

    public bool Locate()
    {
        Reset();
        if (!SafeIsLoaded())
        {
            FailureReason = "Customize+ is still loading (or is disabled): Dalamud does not report it as loaded.";
            return false;
        }

        string? failure = null;
        foreach (var context in SafeContexts())
        {
            if (context == _ownContext)
                continue;

            var assembly = FindAssembly(context, CplusMembers.CplusAssembly);
            if (assembly == null)
                continue;

            //an unloading copy (after an update or reload) can sit next to the live one; a stopped copy fails its provider
            //probe, so normally one passes. Should several, the highest Customize+ version wins, and on equal versions the
            //later one in the search order (AssemblyLoadContext.All lists contexts by creation, except where a collected
            //context's slot was reused).
            if (TryReach(context, assembly, out var plugin, out var provider, out var reason))
            {
                if (Provider != null && assembly.GetName().Version < Version)
                    continue;

                Context  = context;
                Assembly = assembly;
                Plugin   = plugin;
                Provider = provider;
                continue;
            }

            if (failure == null && Provider == null)
            {
                failure  = reason;
                Context  = context;
                Assembly = assembly;
            }
        }

        if (Provider != null)
            return true;

        FailureReason = failure ?? $"Customize+ is not loaded: no plugin load context holds an assembly named {CplusMembers.CplusAssembly}.";
        return false;
    }

    /// <summary> A type by assembly simple name and full name, from Customize+'s load context; the resolver for <see cref="CplusBinder"/>. </summary>
    public Type? ResolveType(string assemblyName, string fullName)
    {
        if (Context == null)
            return null;

        try
        {
            if (!_assemblies.TryGetValue(assemblyName, out var assembly))
            {
                assembly = FindOrLoadAssembly(Context, assemblyName);
                if (assembly == null)
                    return null;

                _assemblies[assemblyName] = assembly;
            }

            return assembly.GetType(fullName, false);
        }
        catch
        {
            return null;
        }
    }

    /// <summary> A live Customize+ service by its type entry, or null when not located or not registered. </summary>
    public object? GetService(CplusMember type)
        => GetService(type.Assembly, type.TypeName);

    /// <summary>
    /// A live Customize+ service, or null when not located, not registered or failing (reason in <see cref="FailureReason"/>).
    /// A disposed provider means Customize+ stopped: the locator then drops it, so <see cref="IsLocated"/> turns false.
    /// </summary>
    public object? GetService(string assemblyName, string fullName)
    {
        if (Provider == null || ResolveType(assemblyName, fullName) is not { } type)
            return null;

        try
        {
            return Provider.GetService(type);
        }
        catch (ObjectDisposedException)
        {
            Plugin        = null;
            Provider      = null;
            FailureReason = "Customize+ has stopped: its service provider is disposed. Locate it again.";
            return null;
        }
        catch (Exception ex)
        {
            FailureReason = $"Resolving {fullName} from Customize+ failed: {ex.GetType().Name}: {ex.Message}";
            return null;
        }
    }

    //an entry other than ours (which still shares the InternalName) that Dalamud reports loaded
    private static bool IsCustomizePlusLoaded(IDalamudPluginInterface pluginInterface)
        => pluginInterface.InstalledPlugins.Any(p
            => p.InternalName == CplusMembers.CplusAssembly && p.IsLoaded && p.Name != pluginInterface.Manifest.Name);

    private bool SafeIsLoaded()
    {
        try
        {
            return _isLoaded();
        }
        catch
        {
            return false;
        }
    }

    private bool TryReach(AssemblyLoadContext context, Assembly assembly, out object? plugin, out IServiceProvider? provider, out string reason)
    {
        plugin   = null;
        provider = null;
        try
        {
            var where = $"(load context '{context.Name}', Customize+ {assembly.GetName().Version})";
            var ecommons = FindOrLoadAssembly(context, CplusMembers.ECommonsAssembly);
            if (ecommons == null)
            {
                reason = $"Customize+ is loaded but its {CplusMembers.ECommonsAssembly} is not {where}.";
                return false;
            }

            var instanceField = ecommons.GetType(CplusMembers.ECommonsMainType, false)
                ?.GetField(CplusMembers.ECommonsInstance.Name, BindingFlags.Public | BindingFlags.Static);
            if (instanceField == null)
            {
                reason = $"{CplusMembers.ECommonsMainType}.{CplusMembers.ECommonsInstance.Name} not found {where}.";
                return false;
            }

            plugin = instanceField.GetValue(null);
            if (plugin == null)
            {
                reason = $"Customize+ is loaded but not running: {CplusMembers.ECommonsInstance.Name} is null, so it is starting, stopping or failed to start {where}.";
                return false;
            }

            var pluginType = assembly.GetType(CplusMembers.PluginType, false);
            if (pluginType == null || !pluginType.IsInstanceOfType(plugin))
            {
                reason = $"{CplusMembers.ECommonsInstance.Name} is {plugin.GetType().FullName}, not {CplusMembers.PluginType} {where}.";
                return false;
            }

            var servicesField = pluginType.GetField(CplusMembers.PluginServices.Name, BindingFlags.NonPublic | BindingFlags.Instance);
            if (servicesField == null)
            {
                reason = $"{CplusMembers.PluginType}.{CplusMembers.PluginServices.Name} not found {where}.";
                return false;
            }

            var services = servicesField.GetValue(plugin);
            var providerProperty = services?.GetType().GetProperty(CplusMembers.ServiceManagerProvider.Name, BindingFlags.Public | BindingFlags.Instance);
            if (services == null || providerProperty == null)
            {
                reason = services == null
                    ? $"Customize+ has no service manager yet {where}."
                    : $"{services.GetType().FullName}.{CplusMembers.ServiceManagerProvider.Name} not found {where}.";
                return false;
            }

            provider = providerProperty.GetValue(services) as IServiceProvider;
            if (provider == null)
            {
                reason = $"Customize+'s service provider is not built yet {where}.";
                return false;
            }

            //a stopped copy keeps its instance until ECommonsLite's dispose, but its provider is disposed first
            try
            {
                provider.GetService(typeof(IServiceProvider));
            }
            catch (ObjectDisposedException)
            {
                provider = null;
                reason   = $"Customize+ has stopped: its service provider is disposed {where}.";
                return false;
            }

            reason = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            plugin   = null;
            provider = null;
            reason   = $"Reaching Customize+ failed in load context '{context.Name}': {ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    private IEnumerable<AssemblyLoadContext> SafeContexts()
    {
        try
        {
            return _contexts().ToList();
        }
        catch
        {
            return [];
        }
    }

    private static Assembly? FindAssembly(AssemblyLoadContext context, string name)
    {
        try
        {
            return context.Assemblies.FirstOrDefault(a => a.GetName().Name == name);
        }
        catch
        {
            //a context being unloaded can refuse
            return null;
        }
    }

    //a dependency Customize+ has not touched yet is loaded the way it would load it, from its own folder
    private static Assembly? FindOrLoadAssembly(AssemblyLoadContext context, string name)
    {
        if (FindAssembly(context, name) is { } assembly)
            return assembly;

        try
        {
            return context.LoadFromAssemblyName(new AssemblyName(name));
        }
        catch
        {
            return null;
        }
    }
}
