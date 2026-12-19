using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using CustomizePlusPlus.Bridge;
using Xunit;
using Xunit.Abstractions;
using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Tests.Bridge;

/// <summary>
/// The bridge against the Customize+ the user has installed, loaded into a throwaway load context the way Dalamud loads it.
/// The bind test runs no Customize+ code; the others build a few plain Customize+ objects (templates, profiles, events).
/// Skipped when no upstream Customize+ is installed.
/// </summary>
public class InstalledCplusTests(InstalledCplusFixture cplus, ITestOutputHelper output) : IClassFixture<InstalledCplusFixture>
{
    [InstalledCplusFact]
    public void Locator_FindsTheAssemblyAndReportsItIsNotRunning()
    {
        var locator = cplus.Locator!;

        Assert.False(locator.IsLocated);
        Assert.Same(cplus.Context, locator.Context);
        Assert.Equal(M.CplusAssembly, locator.Assembly!.GetName().Name);
        Assert.NotNull(locator.Version);
        Assert.Contains("not running", locator.FailureReason);
        output.WriteLine($"Customize+ {locator.Version} from {InstalledCplusFixture.Folder} (tested: {locator.IsTestedVersion})");
    }

    [Fact]
    public void Locator_SkipsItsOwnContext_AndSaysCustomizePlusIsNotLoaded()
    {
        //the test process's Default context holds our own assembly (CustomizePlusPlus) and no Customize+
        var locator = new CplusLocator(() => [AssemblyLoadContext.Default], AssemblyLoadContext.Default);

        Assert.False(locator.Locate());
        Assert.Null(locator.Context);
        Assert.StartsWith("Customize+ is not loaded", locator.FailureReason);
    }

    [Fact]
    public void Locator_WhileDalamudHasNotLoadedCustomizePlus_SaysItIsStillLoadingAndSearchesNothing()
    {
        var searched = false;
        var locator = new CplusLocator(() =>
        {
            searched = true;
            return [];
        }, null, () => false);

        Assert.False(locator.Locate());
        Assert.False(searched);
        Assert.StartsWith("Customize+ is still loading", locator.FailureReason);
    }

    [InstalledCplusFact]
    public void Locator_ReachesARunningCustomizePlus_AndDropsItOnceItsProviderIsDisposed()
    {
        var context = InstalledCplusFixture.NewContext();
        try
        {
            var provider = InstalledCplusFixture.Start(context, out var templateChanged);
            var locator = new CplusLocator(() => [context], null);

            Assert.True(locator.Locate(), locator.FailureReason);
            Assert.Same(context, locator.Context);
            Assert.Equal(M.PluginType, locator.Plugin!.GetType().FullName);
            Assert.Same(templateChanged, locator.GetService(M.TemplateChanged));
            Assert.Null(locator.GetService(M.ProfileChanged)); //not registered
            Assert.True(locator.IsLocated);

            provider.Dispose();

            Assert.Null(locator.GetService(M.TemplateChanged));
            Assert.False(locator.IsLocated);
            Assert.Contains("disposed", locator.FailureReason);
        }
        finally
        {
            context.Unload();
        }
    }

    [InstalledCplusFact]
    public void Locator_PrefersTheRunningCopyOverAStoppedOne_InEitherOrder()
    {
        var stopped = InstalledCplusFixture.NewContext();
        var running = InstalledCplusFixture.NewContext();
        try
        {
            InstalledCplusFixture.Start(stopped, out _).Dispose();
            using var provider = InstalledCplusFixture.Start(running, out _);

            var before = new CplusLocator(() => [stopped, running], null);
            var after = new CplusLocator(() => [running, stopped], null);

            Assert.True(before.Locate(), before.FailureReason);
            Assert.Same(running, before.Context);
            Assert.True(after.Locate(), after.FailureReason);
            Assert.Same(running, after.Context);

            var onlyStopped = new CplusLocator(() => [stopped], null);
            Assert.False(onlyStopped.Locate());
            Assert.Contains("stopped", onlyStopped.FailureReason);
        }
        finally
        {
            stopped.Unload();
            running.Unload();
        }
    }

    [InstalledCplusFact]
    public void Locator_TwoRunningCopiesOfOneVersion_TakesTheLaterOne()
    {
        var first = InstalledCplusFixture.NewContext();
        var second = InstalledCplusFixture.NewContext();
        try
        {
            using var firstProvider = InstalledCplusFixture.Start(first, out _);
            using var secondProvider = InstalledCplusFixture.Start(second, out _);
            var locator = new CplusLocator(() => [first, second], null);

            Assert.True(locator.Locate(), locator.FailureReason);
            Assert.Same(second, locator.Context);
        }
        finally
        {
            first.Unload();
            second.Unload();
        }
    }

    [InstalledCplusFact]
    public void Binder_EveryTableEntryBindsAgainstTheInstalledCustomizePlus()
    {
        var result = cplus.Bind!;

        Assert.True(result.Success, $"{result.Problems.Count} problems:\n{string.Join("\n", result.Problems)}");
        output.WriteLine($"{M.All.Count} entries bound against Customize+ {cplus.Locator!.Version}");
    }

    [InstalledCplusFact]
    public void Reader_CopiesARealTemplateAndProfile()
    {
        var binding = cplus.Binding;
        var reader = new CplusReader(binding);
        var bone = new CplusBoneData(new Vector3(0.01f, 0, 0), new Vector3(0, 10, 0), new Vector3(1.25f, 1, 1), new Vector3(1, 1.1f, 1),
            false, true, true, true);

        var template = Activator.CreateInstance(binding.TypeOf(M.TemplateName))!;
        SetProperty(template, "Name", "Chest");
        ((IDictionary)binding.Get(M.TemplateBones, template)!)["j_mune_l"] = reader.ToBoneTransform(bone);
        var path = binding.Get(M.TemplatePath, template)!;
        SetField(path, "Folder", "Body/Upper");
        SetField(path, "CurrentPath", "Body/Upper/Chest");

        var data = reader.ReadTemplate(template);

        Assert.Equal("Chest", data.Name);
        Assert.Equal(bone, Assert.Single(data.Bones).Value);
        Assert.Equal(("Body/Upper/Chest", "Body/Upper"), (data.FullPath, data.FolderPath));
        Assert.Equal(binding.Get(M.TemplateUniqueId, template), data.UniqueId);

        var profile = Activator.CreateInstance(binding.TypeOf(M.ProfileName))!;
        SetProperty(profile, "Name", "Mine");
        SetProperty(profile, "Priority", 3);
        ((IList)binding.Get(M.ProfileTemplates, profile)!).Add(template);
        ((HashSet<Guid>)binding.Get(M.ProfileDisabledTemplates, profile)!).Add(data.UniqueId);
        ((IList)binding.Get(M.ProfileCharacters, profile)!).Add(MakePlayer(binding, "Some Name", 40));

        var profileData = reader.ReadProfile(profile);

        Assert.Equal(("Mine", 3, false), (profileData.Name, profileData.Priority, profileData.IsTemporary));
        Assert.Null(profileData.TemporaryTemplates);
        Assert.Equal(new[] { data.UniqueId }, profileData.Templates);
        Assert.Equal(new[] { data.UniqueId }, profileData.DisabledTemplates);
        var player = Convert.ToInt32(Enum.Parse(binding.TypeOf(M.ActorType).Assembly.GetType(M.IdentifierTypeType)!, "Player"));
        Assert.Equal(new CplusActorData(player, "Some Name", 40, 1, 0), Assert.Single(profileData.Characters));
    }

    [InstalledCplusFact]
    public void Reader_TakesCustomizePlusDeleteModifierApartAndBuildsItAgain()
    {
        var reader = new CplusReader(cplus.Binding);
        var ours = new Luna.DoubleModifier(Luna.ModifierHotkey.Control, Luna.ModifierHotkey.Alt);

        var theirs = reader.ToDoubleModifier(ours);

        Assert.Equal(M.DoubleModifierType, theirs.GetType().FullName);
        Assert.NotEqual(typeof(Luna.DoubleModifier), theirs.GetType()); //Customize+'s own copy of Luna
        Assert.Equal(ours, reader.ReadDoubleModifier(theirs));
        Assert.Equal(Luna.DoubleModifier.NoKey, reader.ReadDoubleModifier(reader.ToDoubleModifier(Luna.DoubleModifier.NoKey)));
    }

    [InstalledCplusFact]
    public void Events_ForwardTemplateAndProfileChangesAndUnsubscribe()
    {
        var binding = cplus.Binding;
        var templateChanged = Activator.CreateInstance(binding.TypeOf(M.TemplateChanged), [null])!;
        var profileChanged = Activator.CreateInstance(binding.TypeOf(M.ProfileChanged), [null])!;
        var template = Activator.CreateInstance(binding.TypeOf(M.TemplateName))!;
        var errors = new List<string>();
        var templates = new List<CplusChange>();
        var profiles = new List<CplusChange>();

        using (var events = new CplusEvents(binding, templateChanged, profileChanged, (what, ex) => errors.Add($"{what}: {ex}")))
        {
            events.TemplateChanged += templates.Add;
            events.ProfileChanged += profiles.Add;
            Assert.True(HasSubscribers(templateChanged));

            Fire(templateChanged, TypeEnum(binding, M.TcArgsType), "UpdatedBone", template, "j_mune_l");
            Fire(profileChanged, TypeEnum(binding, M.PcArgsType), "ReloadedAll", null, null);
        }

        Assert.Empty(errors);
        var change = Assert.Single(templates);
        Assert.Equal(new CplusChange(4, "UpdatedBone", (Guid)binding.Get(M.TemplateUniqueId, template)!), change);
        Assert.Equal(new CplusChange(13, "ReloadedAll", Guid.Empty), Assert.Single(profiles));
        Assert.False(HasSubscribers(templateChanged));
        Assert.False(HasSubscribers(profileChanged));
    }

    [InstalledCplusFact]
    public void Events_UnsubscribingAfterCustomizePlusDisposedItsEventsReportsNoError()
    {
        var binding = cplus.Binding;
        var templateChanged = Activator.CreateInstance(binding.TypeOf(M.TemplateChanged), [null])!;
        var profileChanged = Activator.CreateInstance(binding.TypeOf(M.ProfileChanged), [null])!;
        var errors = new List<string>();
        var events = new CplusEvents(binding, templateChanged, profileChanged, (what, ex) => errors.Add($"{what}: {ex}"));

        ((IDisposable)templateChanged).Dispose(); //Customize+ unloading first disposes its events' locks
        ((IDisposable)profileChanged).Dispose();
        events.Dispose();

        Assert.Empty(errors);
    }

    [InstalledCplusFact]
    public void Events_AThrowingSubscriberStopsNeitherTheOthersNorReachesCustomizePlus()
    {
        var binding = cplus.Binding;
        var templateChanged = Activator.CreateInstance(binding.TypeOf(M.TemplateChanged), [null])!;
        var profileChanged = Activator.CreateInstance(binding.TypeOf(M.ProfileChanged), [null])!;
        var errors = new List<string>();
        var received = new List<CplusChange>();
        using var events = new CplusEvents(binding, templateChanged, profileChanged, (what, _) => errors.Add(what));
        events.TemplateChanged += _ => throw new InvalidOperationException("first");
        events.TemplateChanged += received.Add;
        events.TemplateChanged += _ => throw new InvalidOperationException("third");

        Fire(templateChanged, TypeEnum(binding, M.TcArgsType), "ReloadedAll", null, null);

        Assert.Equal(2, errors.Count);
        Assert.Single(received);
    }

    [InstalledCplusFact]
    public void Events_AThrowingErrorHandlerDoesNotReachCustomizePlus()
    {
        var binding = cplus.Binding;
        var templateChanged = Activator.CreateInstance(binding.TypeOf(M.TemplateChanged), [null])!;
        var profileChanged = Activator.CreateInstance(binding.TypeOf(M.ProfileChanged), [null])!;
        var received = new List<CplusChange>();
        using var events = new CplusEvents(binding, templateChanged, profileChanged, (_, _) => throw new InvalidOperationException("handler"));
        events.TemplateChanged += _ => throw new InvalidOperationException("subscriber");
        events.TemplateChanged += received.Add;

        Fire(templateChanged, TypeEnum(binding, M.TcArgsType), "ReloadedAll", null, null); //would throw if anything escaped

        Assert.Single(received);
    }

    //args is Arguments(Type, Template/Profile, Data); EventBase.Invoke takes it by in-reference
    private static void Fire(object @event, Type typeEnum, string type, object? item, object? data)
    {
        var argumentsType = typeEnum.DeclaringType!.GetNestedType("Arguments")!;
        var arguments = Activator.CreateInstance(argumentsType, Enum.Parse(typeEnum, type), item, data);
        @event.GetType().GetMethod("Invoke", BindingFlags.Public | BindingFlags.Instance)!.Invoke(@event, [arguments]);
    }

    private static Type TypeEnum(CplusBinding binding, CplusMember argumentsType)
        => ((PropertyInfo)binding.MemberOf(argumentsType)).PropertyType;

    private static bool HasSubscribers(object @event)
        => (bool)@event.GetType().GetProperty("HasSubscribers")!.GetValue(@event)!;

    //ActorIdentifier(IdentifierType, ObjectKind, WorldId, NpcId, ByteString) is internal; Penumbra's ActorManager would check the name
    private static object MakePlayer(CplusBinding binding, string name, ushort world)
    {
        var constructor = binding.TypeOf(M.ActorType).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(c => c.GetParameters()[2].ParameterType.Name == "WorldId");
        var parameters = constructor.GetParameters();
        return constructor.Invoke(
        [
            Enum.Parse(parameters[0].ParameterType, "Player"),
            Enum.ToObject(parameters[1].ParameterType, 1),
            Activator.CreateInstance(parameters[2].ParameterType, world),
            binding.New(M.NpcIdNew, 0u),
            binding.Call(M.ByteStringFromString, null, name, null),
        ]);
    }

    private static void SetProperty(object target, string name, object value)
        => target.GetType().GetProperty(name)!.SetValue(target, value);

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name)!.SetValue(target, value);
}

/// <summary> Skips when no upstream Customize+ is installed. </summary>
public sealed class InstalledCplusFactAttribute : FactAttribute
{
    public InstalledCplusFactAttribute()
    {
        if (InstalledCplusFixture.Folder == null)
            Skip = $"No upstream Customize+ installed under {InstalledCplusFixture.PluginsFolder}.";
    }
}

/// <summary> The installed Customize+ in a collectible load context, located and bound once per test class. </summary>
public sealed class InstalledCplusFixture : IDisposable
{
    public static readonly string PluginsFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "XIVLauncher", "installedPlugins", "CustomizePlus");

    private static readonly string DalamudFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "XIVLauncher", "addon", "Hooks", "dev");

    /// <summary> Newest installed version folder whose manifest is upstream's ("Customize+", not Customize++), or null. </summary>
    public static readonly string? Folder = FindFolder();

    public InstalledCplusFixture()
    {
        if (Folder == null)
            return;

        Context = NewContext();
        Locator = new CplusLocator(() => [Context], null);
        Locator.Locate();
        Bind = CplusBinder.Bind(M.All, Locator.ResolveType);
    }

    /// <summary> A fresh load context holding the installed Customize+; the caller unloads it. </summary>
    internal static AssemblyLoadContext NewContext()
    {
        var context = new PluginContext(Folder!);
        context.LoadFromAssemblyPath(Path.Combine(Folder!, "CustomizePlus.dll"));
        return context;
    }

    /// <summary>
    /// Make <paramref name="context"/>'s Customize+ look running, the way its constructor leaves it: ECommonsLiteMain.Instance is
    /// a CustomizePlus.CustomizePlus (not constructed) whose _services is a Luna ServiceManager (not constructed) holding a built
    /// provider with one service, a TemplateChanged. Disposing the returned provider makes it look stopped.
    /// </summary>
    internal static IDisposable Start(AssemblyLoadContext context, out object templateChanged)
    {
        const string di = "Microsoft.Extensions.DependencyInjection";
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        Assembly Load(string name)
            => context.LoadFromAssemblyName(new AssemblyName(name));

        var cplus = Load(M.CplusAssembly);
        var container = Load(di);
        var abstractions = Load(di + ".Abstractions");
        var collectionInterface = abstractions.GetType(di + ".IServiceCollection")!;

        var collection = Activator.CreateInstance(container.GetType(di + ".ServiceCollection")!)!;
        templateChanged = Activator.CreateInstance(cplus.GetType(M.TemplateChangedType)!, [null])!;
        abstractions.GetType(di + ".ServiceCollectionServiceExtensions")!
            .GetMethod("AddSingleton", [collectionInterface, typeof(Type), typeof(object)])!
            .Invoke(null, [collection, templateChanged.GetType(), templateChanged]);
        var provider = container.GetType(di + ".ServiceCollectionContainerBuilderExtensions")!
            .GetMethod("BuildServiceProvider", [collectionInterface])!
            .Invoke(null, [collection])!;

        var services = RuntimeHelpers.GetUninitializedObject(Load(M.LunaAssembly).GetType(M.ServiceManagerType)!);
        services.GetType().GetField("<Provider>k__BackingField", instance)!.SetValue(services, provider);
        var plugin = RuntimeHelpers.GetUninitializedObject(cplus.GetType(M.PluginType)!);
        plugin.GetType().GetField(M.PluginServices.Name, instance)!.SetValue(plugin, services);
        Load(M.ECommonsAssembly).GetType(M.ECommonsMainType)!.GetField(M.ECommonsInstance.Name)!.SetValue(null, plugin);
        return (IDisposable)provider;
    }

    internal AssemblyLoadContext? Context { get; }

    internal CplusLocator? Locator { get; }

    internal CplusBindResult? Bind { get; }

    internal CplusBinding Binding
        => Bind?.Binding ?? throw new InvalidOperationException($"Binding failed:\n{string.Join("\n", Bind?.Problems ?? [])}");

    public void Dispose()
        => Context?.Unload();

    private static string? FindFolder()
    {
        if (!Directory.Exists(PluginsFolder))
            return null;

        return Directory.EnumerateDirectories(PluginsFolder)
            .Where(d => File.Exists(Path.Combine(d, "CustomizePlus.dll")) && IsUpstream(Path.Combine(d, "CustomizePlus.json")))
            .OrderByDescending(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version())
            .FirstOrDefault();
    }

    private static bool IsUpstream(string manifest)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(manifest));
            return json.RootElement.TryGetProperty("Name", out var name) && name.GetString() == "Customize+";
        }
        catch
        {
            return false;
        }
    }

    //plugin folder first, then Dalamud's assemblies; the runtime's own assemblies stay shared, as in game
    private sealed class PluginContext(string folder) : AssemblyLoadContext("CustomizePlus", true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            var file = name.Name + ".dll";
            if (File.Exists(Path.Combine(folder, file)))
                return LoadFromAssemblyPath(Path.Combine(folder, file));
            if (File.Exists(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), file)))
                return null;
            if (File.Exists(Path.Combine(DalamudFolder, file)))
                return LoadFromAssemblyPath(Path.Combine(DalamudFolder, file));

            return null;
        }
    }
}
