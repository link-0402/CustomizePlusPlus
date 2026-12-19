using System.Collections;
using CustomizePlusPlus.Core.Data;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Bridge;

public enum CplusBridgeState
{
    /// <summary> No running Customize+ was found. </summary>
    NotLoaded,

    /// <summary> Customize+'s assembly is there but it is not reachable yet (starting, stopping); retried every few seconds. </summary>
    Loading,

    /// <summary> Customize+ runs but some of the members the bridge needs are missing or changed, see <see cref="CplusBridge.MissingMembers"/>. </summary>
    Unsupported,

    /// <summary> Bound to the running Customize+: reads, writes and events work. </summary>
    Ready,
}

/// <summary>
/// The one connection to the running Customize+: finds it (<see cref="CplusLocator"/>), binds the member table, reads its
/// templates and profiles (<see cref="CplusReader"/>), forwards its events (<see cref="CplusEvents"/>) and makes every write
/// (<see cref="ICplusWrites"/>) on its live objects. Located at start and again whenever Dalamud loads or unloads a plugin named
/// CustomizePlus, always on the framework thread, where Customize+ changes its data.
/// </summary>
public sealed partial class CplusBridge : IDisposable, ICplusWrites, ICplusEditor, ICplusSettings
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly CplusLocator _locator;
    private readonly Action<Action> _runOnFramework;
    private readonly Logger? _logger;
    private readonly IDalamudPluginInterface? _pluginInterface;
    private readonly IFramework? _framework;

    private CplusBinding? _binding;
    private CplusReader? _reader;
    private CplusEvents? _events;
    private object? _templateManager;
    private object? _profileManager;
    private object? _editorManager;
    private object? _templateFileSystem;
    private object? _profileFileSystem;
    private object? _actorManager;
    private object? _configuration;
    private object? _hookingService;
    private object? _armatureManager;
    private object? _pcpService;
    private object? _uiBuilder;
    private DateTime _nextRetry;
    private DateTime _nextTick;
    private bool _started;
    private bool _disposed;
    private bool _editorReadFailing;

    /// <summary> Not located yet: <see cref="Start"/> does that, once everything that follows the bridge exists. </summary>
    public CplusBridge(IDalamudPluginInterface pluginInterface, IFramework framework, Logger logger)
        : this(new CplusLocator(pluginInterface), action => framework.RunOnFrameworkThread(action), logger, locateNow: false)
    {
        _pluginInterface = pluginInterface;
        _framework = framework;
    }

    /// <summary>
    /// Subscribe to plugin loads and the framework, and queue the first location. Call once, from the plugin constructor after
    /// the managers and file systems that follow <see cref="StateChanged"/> exist, so none misses the first state.
    /// </summary>
    public void Start()
    {
        if (_started || _disposed || _pluginInterface == null || _framework == null)
            return;

        _started = true;
        _pluginInterface.ActivePluginsChanged += OnActivePluginsChanged;
        _framework.Update += OnUpdate;
        _runOnFramework(Relocate);
    }

    /// <summary> A bridge over <paramref name="locator"/> without Dalamud, located at once; for tests. </summary>
    /// <param name="runOnFramework"> Runs an action on the framework thread; tests run it at once. </param>
    internal static CplusBridge ForLocator(CplusLocator locator, Action<Action> runOnFramework, Logger? logger)
        => new(locator, runOnFramework, logger, locateNow: true);

    private CplusBridge(CplusLocator locator, Action<Action> runOnFramework, Logger? logger, bool locateNow)
    {
        _locator = locator;
        _runOnFramework = runOnFramework;
        _logger = logger;
        if (locateNow)
            _runOnFramework(Relocate);
    }

    public CplusBridgeState State { get; private set; } = CplusBridgeState.NotLoaded;

    public bool IsReady
        => State == CplusBridgeState.Ready;

    /// <summary> What failed to bind, while <see cref="State"/> is <see cref="CplusBridgeState.Unsupported"/>. </summary>
    public IReadOnlyList<string> MissingMembers { get; private set; } = [];

    /// <summary> Why the bridge isn't ready, null when it is. </summary>
    public string? FailureReason { get; private set; }

    /// <summary> The bound Customize+'s version, null unless ready. </summary>
    public Version? Version { get; private set; }

    public bool IsTestedVersion
        => Version != null && Version == CplusLocator.TestedVersion;

    /// <summary> After a (re)location changed the state, the version or the bound Customize+ instance: everything read before may be stale. </summary>
    public event Action? StateChanged;

    /// <summary> About once a second on the framework thread while ready: for the checks of what Customize+ changes without an event. </summary>
    internal event Action? Tick;

    internal event Action<CplusChange>? TemplateChanged;

    internal event Action<CplusChange>? ProfileChanged;

    /// <summary> Customize+ moved or renamed something in a folder tree (true: the profile tree). </summary>
    internal event Action<bool>? TreeChanged;

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        if (_started)
        {
            _pluginInterface!.ActivePluginsChanged -= OnActivePluginsChanged;
            _framework!.Update -= OnUpdate;
        }
        Drop();
    }

    /// <summary> Whether a relocation changed what the bridge is bound to: a retry that finds the same is no change. </summary>
    internal static bool IsNewBinding(CplusBridgeState oldState, Version? oldVersion, object? oldInstance,
        CplusBridgeState newState, Version? newVersion, object? newInstance)
        => oldState != newState || oldVersion != newVersion || !ReferenceEquals(oldInstance, newInstance);

    /// <summary> Find Customize+ again and rebind; raises <see cref="StateChanged"/> if that changed anything. Call on the framework thread. </summary>
    internal void Relocate()
    {
        if (_disposed)
            return;

        _nextRetry = DateTime.UtcNow + RetryInterval;

        //finding the very instance bound already keeps everything: its events, our editor on its editor, every reader
        if (State == CplusBridgeState.Ready && FindsBoundInstance())
            return;

        var (oldState, oldVersion, oldInstance, oldReason) = (State, Version, _templateManager, FailureReason);
        Drop();
        try
        {
            Bind();
        }
        catch (Exception ex)
        {
            Drop();
            State = CplusBridgeState.Loading;
            FailureReason = $"Binding Customize+ failed: {ex.GetType().Name}: {ex.Message}";
        }

        var changed = IsNewBinding(oldState, oldVersion, oldInstance, State, Version, _templateManager);
        if (changed || FailureReason != oldReason)
        {
            if (State == CplusBridgeState.Ready)
                _logger?.Information($"Bound to Customize+ {Version}{(IsTestedVersion ? string.Empty : $" (tested with {CplusLocator.TestedVersion})")}.");
            else
                _logger?.Information($"Customize+ bridge {State}: {FailureReason}");
        }

        if (!changed)
            return;

        try
        {
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _logger?.Error($"A Customize+ bridge StateChanged subscriber failed:\n{ex}");
        }
    }

    /// <summary> Whether a relocation found the Customize+ instance and version the bridge is bound to: it keeps the binding then. </summary>
    internal static bool KeepsBinding(CplusBridgeState state, Version? version, object? instance, Version? foundVersion, object? foundInstance)
        => state == CplusBridgeState.Ready && instance != null && version == foundVersion && ReferenceEquals(instance, foundInstance);

    //only located, nothing bound: a disposed Customize+ has no services any more, so it never counts as the same
    private bool FindsBoundInstance()
    {
        try
        {
            return _locator.Locate() && KeepsBinding(State, Version, _templateManager, _locator.Version, _locator.GetService(M.TemplateManager));
        }
        catch (Exception ex)
        {
            _logger?.Debug($"Customize+ bridge: finding the bound Customize+ again failed, binding anew: {ex.Message}");
            return false;
        }
    }

    private void Bind()
    {
        if (!_locator.Locate())
        {
            State = _locator.Context != null ? CplusBridgeState.Loading : CplusBridgeState.NotLoaded;
            FailureReason = _locator.FailureReason;
            _locator.Reset(); //a copy that is stopping must not be kept from unloading between retries
            return;
        }

        var result = CplusBinder.Bind(M.All, _locator.ResolveType);
        if (!result.Success)
        {
            State = CplusBridgeState.Unsupported;
            MissingMembers = result.Problems;
            FailureReason = $"Customize+ {_locator.Version} changed {result.Problems.Count} member(s) the bridge needs.";
            _locator.Reset();
            return;
        }

        var templateManager    = _locator.GetService(M.TemplateManager);
        var profileManager     = _locator.GetService(M.ProfileManager);
        var editorManager      = _locator.GetService(M.EditorManager);
        var templateFileSystem = _locator.GetService(M.TemplateFileSystem);
        var profileFileSystem  = _locator.GetService(M.ProfileFileSystem);
        var templateChanged    = _locator.GetService(M.TemplateChanged);
        var profileChanged     = _locator.GetService(M.ProfileChanged);
        var actorManager       = _locator.GetService(M.ActorManager);
        var configuration      = _locator.GetService(M.Configuration);
        var hookingService     = _locator.GetService(M.HookingService);
        var armatureManager    = _locator.GetService(M.ArmatureManager);
        var pcpService         = _locator.GetService(M.PcpService);
        var uiBuilder          = _locator.GetService(M.UiBuilder);
        if (templateManager == null || profileManager == null || editorManager == null || templateFileSystem == null || profileFileSystem == null
         || templateChanged == null || profileChanged == null || actorManager == null || configuration == null || hookingService == null
         || armatureManager == null || pcpService == null || uiBuilder == null)
        {
            State = CplusBridgeState.Loading;
            FailureReason = _locator.FailureReason ?? "Customize+ runs but not all of its services are registered yet.";
            _locator.Reset();
            return;
        }

        var events = new CplusEvents(result.Binding!, templateChanged, profileChanged, OnEventError, templateFileSystem, profileFileSystem);
        //our handlers read Customize+ again and change UI state: on the framework thread, where Customize+ changes its lists
        events.TemplateChanged += c => _runOnFramework(() => Raise(TemplateChanged, c, "TemplateChanged"));
        events.ProfileChanged  += c => _runOnFramework(() => Raise(ProfileChanged, c, "ProfileChanged"));
        events.TreeChanged     += p => _runOnFramework(() => Raise(TreeChanged, p, "TreeChanged"));

        _binding            = result.Binding;
        _reader             = new CplusReader(_binding!);
        _events             = events;
        _templateManager    = templateManager;
        _profileManager     = profileManager;
        _editorManager      = editorManager;
        _templateFileSystem = templateFileSystem;
        _profileFileSystem  = profileFileSystem;
        _actorManager       = actorManager;
        _configuration      = configuration;
        _hookingService     = hookingService;
        _armatureManager    = armatureManager;
        _pcpService         = pcpService;
        _uiBuilder          = uiBuilder;
        Version             = _locator.Version;
        FailureReason       = null;
        State               = CplusBridgeState.Ready;
    }

    private void Drop()
    {
        _events?.Dispose();
        _events             = null;
        _binding            = null;
        _reader             = null;
        _templateManager    = null;
        _profileManager     = null;
        _editorManager      = null;
        _templateFileSystem = null;
        _profileFileSystem  = null;
        _actorManager       = null;
        _configuration      = null;
        _hookingService     = null;
        _armatureManager    = null;
        _pcpService         = null;
        _uiBuilder          = null;
        _settingsReadFailing = false;
        Version             = null;
        MissingMembers      = [];
        State               = CplusBridgeState.NotLoaded;

        //the locator holds Customize+'s load context and assemblies: nothing of Customize+ stays reachable from here, so it can unload
        _locator.Reset();
    }

    private void OnActivePluginsChanged(IActivePluginsChangedEventArgs args)
    {
        if (args.AffectedInternalNames.Contains(M.CplusAssembly))
            _runOnFramework(Relocate);
    }

    private void OnUpdate(IFramework _)
    {
        var now = DateTime.UtcNow;
        if (State == CplusBridgeState.Loading && now >= _nextRetry)
            Relocate();

        if (State != CplusBridgeState.Ready || now < _nextTick)
            return;

        _nextTick = now + TickInterval;
        foreach (var subscriber in Tick?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action)subscriber)();
            }
            catch (Exception ex)
            {
                _logger?.Error($"A Customize+ bridge Tick subscriber failed:\n{ex}");
            }
        }
    }

    private void OnEventError(string what, Exception ex)
        => _logger?.Error($"{what}:\n{ex}");

    //one by one: a throwing subscriber stops neither the others nor the framework tick it runs in
    private void Raise<T>(Action<T>? handlers, T argument, string name)
    {
        foreach (var subscriber in handlers?.GetInvocationList() ?? [])
        {
            try
            {
                ((Action<T>)subscriber)(argument);
            }
            catch (Exception ex)
            {
                _logger?.Error($"A subscriber of the forwarded Customize+ {name} event failed:\n{ex}");
            }
        }
    }

    #region Reads

    // A read that throws is a failure, not an empty Customize+: the mirrors stay as they are on null or false. While the bridge
    // isn't ready Customize+ is gone, and the reads are empty.

    /// <summary> Every template; empty while not ready, null when the read failed. </summary>
    internal IReadOnlyList<CplusTemplateData>? ReadTemplates()
        => TryRead("reading templates", () => _reader!.ReadTemplates(_templateManager!), [], out var data) ? data : null;

    /// <summary> Every profile; empty while not ready, null when the read failed. </summary>
    internal IReadOnlyList<CplusProfileData>? ReadProfiles()
        => TryRead("reading profiles", () => _reader!.ReadProfiles(_profileManager!), [], out var data) ? data : null;

    /// <summary> False when the read failed; else <paramref name="data"/> is null when not ready or Customize+ has no template of that id. </summary>
    internal bool TryReadTemplate(Guid id, out CplusTemplateData? data)
        => TryRead("reading a template", () => LiveTemplate(id) is { } live ? _reader!.ReadTemplate(live) : null, null, out data);

    /// <summary> False when the read failed; else <paramref name="data"/> is null when not ready or Customize+ has no profile of that id. </summary>
    internal bool TryReadProfile(Guid id, out CplusProfileData? data)
        => TryRead("reading a profile", () => LiveProfile(id) is { } live ? _reader!.ReadProfile(live) : null, null, out data);

    /// <summary> The ids of Customize+'s default profile and default local player profile; false when the read failed. </summary>
    internal bool TryReadDefaults(out (Guid? Default, Guid? DefaultLocalPlayer) defaults)
        => TryRead("reading the default profiles",
            () => (_reader!.ReadDefaultProfileId(_profileManager!), _reader.ReadDefaultLocalPlayerProfileId(_profileManager!)),
            ((Guid?)null, (Guid?)null), out defaults);

    /// <summary> See <see cref="CplusStamp"/>; empty while not ready, null when the read failed. </summary>
    internal IReadOnlyList<CplusStamp>? ReadTemplateStamps()
        => TryRead("checking templates", () => _reader!.ReadTemplateStamps(_templateManager!), [], out var data) ? data : null;

    /// <inheritdoc cref="ReadTemplateStamps"/>
    internal IReadOnlyList<CplusStamp>? ReadProfileStamps()
        => TryRead("checking profiles", () => _reader!.ReadProfileStamps(_profileManager!), [], out var data) ? data : null;

    private bool TryRead<T>(string what, Func<T> read, T notReady, out T value)
    {
        if (!IsReady)
        {
            value = notReady;
            return true;
        }

        if (TryRun(read, out value!, out var error))
            return true;

        OnCallFailed(what, error!);
        return false;
    }

    /// <summary> <paramref name="read"/>'s value, or false and the exception it threw. </summary>
    internal static bool TryRun<T>(Func<T> read, out T? value, out Exception? error)
    {
        try
        {
            value = read();
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            value = default;
            error = ex;
            return false;
        }
    }

    private T Read<T>(string what, Func<T> read, T fallback)
    {
        if (!IsReady)
            return fallback;

        try
        {
            return read();
        }
        catch (Exception ex)
        {
            OnCallFailed(what, ex);
            return fallback;
        }
    }

    #endregion

    #region Writes

    Guid? ICplusWrites.CreateTemplate(string name, IReadOnlyDictionary<string, BoneTransform>? bones, bool handlePath)
        => Create("creating a template", () => bones is { Count: > 0 }
            ? _binding!.Call(M.TmCreateWithBones, _templateManager, name, LooseBones(bones), handlePath)
            : _binding!.Call(M.TmCreate, _templateManager, name, handlePath), M.TemplateUniqueId);

    Guid? ICplusWrites.CloneTemplate(Guid source, string name, bool handlePath)
        => Create("cloning a template", () => LiveTemplate(source) is { } live
            ? _binding!.Call(M.TmClone, _templateManager, live, name, handlePath)
            : null, M.TemplateUniqueId);

    bool ICplusWrites.RenameTemplate(Guid template, string name)
        => OnTemplate("renaming a template", template, live => _binding!.Call(M.TmRename, _templateManager, live, name));

    bool ICplusWrites.DeleteTemplate(Guid template)
        => OnTemplate("deleting a template", template, live => _binding!.Call(M.TmDelete, _templateManager, live));

    bool ICplusWrites.SetTemplateWriteProtection(Guid template, bool value)
        => OnTemplate("write-protecting a template", template, live => _binding!.Call(M.TmSetWriteProtection, _templateManager, live, value));

    bool ICplusWrites.SetTemplateBones(Guid template, IReadOnlyDictionary<string, BoneTransform> bones)
        => OnTemplate("changing a template's bones", template, live =>
        {
            var source = _binding!.New(M.TemplateNew);
            FillBones((IDictionary)_binding.Get(M.TemplateBones, source)!, bones);
            _binding.Call(M.TmApplyBoneChangesAndSave, _templateManager, live, source);
        });

    bool ICplusWrites.SetTemplateSource(Guid template, DataSource source)
        => OnTemplate("setting a template's source", template, live => _binding!.Call(M.TmSetSource, _templateManager, live, (int)source));

    bool ICplusWrites.MoveInTree(bool isProfile, Guid item, int levelsUp, string newPath)
        => Write("moving in a folder tree", () =>
        {
            var live = isProfile ? LiveProfile(item) : LiveTemplate(item);
            var node = live == null ? null : _binding!.Get(isProfile ? M.ProfileNode : M.TemplateNode, live);
            for (var i = 0; i < levelsUp && node != null; ++i)
                node = _binding!.Get(M.NodeParent, node);
            if (node == null || (bool)_binding!.Get(M.NodeIsRoot, node)!)
                return false;

            _binding.Call(isProfile ? M.PfsRenameAndMove : M.TfsRenameAndMove, isProfile ? _profileFileSystem : _templateFileSystem, node, newPath);
            return true;
        });

    Guid? ICplusWrites.CreateProfile(string name, bool handlePath)
        => Create("creating a profile", () => _binding!.Call(M.PmCreate, _profileManager, name, handlePath), M.ProfileUniqueId);

    Guid? ICplusWrites.CloneProfile(Guid source, string name, bool handlePath)
        => Create("cloning a profile", () => LiveProfile(source) is { } live
            ? _binding!.Call(M.PmClone, _profileManager, live, name, handlePath)
            : null, M.ProfileUniqueId);

    bool ICplusWrites.RenameProfile(Guid profile, string name)
        => OnProfile("renaming a profile", profile, live => _binding!.Call(M.PmRename, _profileManager, live, name));

    bool ICplusWrites.DeleteProfile(Guid profile)
        => OnProfile("deleting a profile", profile, live => _binding!.Call(M.PmDelete, _profileManager, live));

    bool ICplusWrites.SetProfileEnabled(Guid profile, bool value, bool force)
        => OnProfile("enabling a profile", profile, live => _binding!.Call(M.PmSetEnabled, _profileManager, live, value, force));

    bool ICplusWrites.SetProfilePriority(Guid profile, int value)
        => OnProfile("setting a profile's priority", profile, live => _binding!.Call(M.PmSetPriority, _profileManager, live, value));

    bool ICplusWrites.SetProfileWriteProtection(Guid profile, bool value)
        => OnProfile("write-protecting a profile", profile, live => _binding!.Call(M.PmSetWriteProtection, _profileManager, live, value));

    bool ICplusWrites.AddProfileCharacter(Guid profile, CplusActorData actor)
        => OnProfileResult("adding a character", profile, live
            => _reader!.TryToActorIdentifier(_actorManager!, actor, out var identifier)
             && (bool)_binding!.Call(M.PmAddCharacter, _profileManager, live, identifier)!);

    bool ICplusWrites.DeleteProfileCharacter(Guid profile, CplusActorData actor)
        => OnProfileResult("removing a character", profile, live
            => _reader!.TryToActorIdentifier(_actorManager!, actor, out var identifier)
             && (bool)_binding!.Call(M.PmDeleteCharacter, _profileManager, live, identifier)!);

    bool ICplusWrites.AddProfileTemplate(Guid profile, Guid template)
        => OnProfileResult("adding a template to a profile", profile, live =>
        {
            if (LiveTemplate(template) is not { } liveTemplate)
                return false;

            _binding!.Call(M.PmAddTemplate, _profileManager, live, liveTemplate);
            return true;
        });

    bool ICplusWrites.ChangeProfileTemplate(Guid profile, int index, Guid expected, Guid template)
        => OnProfileSlot("changing a profile's template", profile, index, expected, live =>
        {
            if (LiveTemplate(template) is not { } liveTemplate)
                return false;

            _binding!.Call(M.PmChangeTemplate, _profileManager, live, index, liveTemplate);
            return true;
        });

    bool ICplusWrites.DeleteProfileTemplate(Guid profile, int index, Guid expected)
        => OnProfileSlot("removing a profile's template", profile, index, expected, live =>
        {
            _binding!.Call(M.PmDeleteTemplate, _profileManager, live, index);
            return true;
        });

    bool ICplusWrites.MoveProfileTemplate(Guid profile, int fromIndex, Guid expected, int toIndex)
        => OnProfileSlot("moving a profile's template", profile, fromIndex, expected, live =>
        {
            _binding!.Call(M.PmMoveTemplate, _profileManager, live, fromIndex, toIndex);
            return true;
        });

    bool ICplusWrites.ToggleProfileTemplate(Guid profile, int index, Guid expected)
        => OnProfileSlot("toggling a profile's template", profile, index, expected, live =>
        {
            _binding!.Call(M.PmToggleTemplate, _profileManager, live, index);
            return true;
        });

    bool ICplusWrites.EnableProfileTemplate(Guid profile, Guid template)
        => OnProfileResult("enabling a profile's template", profile, live => (bool)_binding!.Call(M.PmEnableTemplate, _profileManager, live, template)!);

    bool ICplusWrites.DisableProfileTemplate(Guid profile, Guid template)
        => OnProfileResult("disabling a profile's template", profile, live => (bool)_binding!.Call(M.PmDisableTemplate, _profileManager, live, template)!);

    bool ICplusWrites.SetDefaultProfile(Guid? profile)
        => SetDefault("setting the default profile", M.PmSetDefaultProfile, profile);

    bool ICplusWrites.SetDefaultLocalPlayerProfile(Guid? profile)
        => SetDefault("setting the default local player profile", M.PmSetDefaultLocalPlayerProfile, profile);

    bool ICplusWrites.SetProfileSource(Guid profile, DataSource source)
        => OnProfile("setting a profile's source", profile, live => _binding!.Call(M.PmSetSource, _profileManager, live, (int)source));

    private bool SetDefault(string what, CplusMember member, Guid? profile)
        => Write(what, () =>
        {
            object? live = null;
            if (profile is { } id && (live = LiveProfile(id)) == null)
                return false;

            _binding!.Call(member, _profileManager, new object?[] { live });
            return true;
        });

    private Guid? Create(string what, Func<object?> create, CplusMember uniqueId)
    {
        Guid? id = null;
        Write(what, () =>
        {
            if (create() is not { } created)
                return false;

            id = (Guid)_binding!.Get(uniqueId, created)!;
            return true;
        });
        return id;
    }

    private bool OnTemplate(string what, Guid template, Action<object> write)
        => Write(what, () =>
        {
            if (LiveTemplate(template) is not { } live)
                return false;

            write(live);
            return true;
        });

    private bool OnProfile(string what, Guid profile, Action<object> write)
        => OnProfileResult(what, profile, live =>
        {
            write(live);
            return true;
        });

    private bool OnProfileResult(string what, Guid profile, Func<object, bool> write)
        => Write(what, () => LiveProfile(profile) is { } live && write(live));

    //a write by index goes only to the slot holding the template our list showed there: Customize+'s list may have changed under us
    private bool OnProfileSlot(string what, Guid profile, int index, Guid expected, Func<object, bool> write)
        => OnProfileResult(what, profile, live =>
        {
            var templates = _binding!.Get(M.ProfileTemplates, live) as IList;
            if (templates == null || !SlotHolds(templates.Count, index, expected, i => (Guid)_binding.Get(M.TemplateUniqueId, templates[i]!)!))
            {
                _logger?.Warning($"Customize+ bridge: {what} refused, slot {index} no longer holds template {expected}.");
                return false;
            }

            return write(live);
        });

    /// <summary> Whether slot <paramref name="index"/> of a list of <paramref name="count"/> templates holds <paramref name="expected"/>. </summary>
    internal static bool SlotHolds(int count, int index, Guid expected, Func<int, Guid> idAt)
        => index >= 0 && index < count && idAt(index) == expected;

    private bool Write(string what, Func<bool> write)
    {
        if (!IsReady)
            return false;

        try
        {
            return write();
        }
        catch (Exception ex)
        {
            OnCallFailed(what, ex);
            return false;
        }
    }

    //a disposed object means Customize+ stopped under us: find it again (or find it gone) on the next framework tick
    private void OnCallFailed(string what, Exception ex)
    {
        _logger?.Error($"Customize+ bridge: {what} failed:\n{ex}");
        if (ex is ObjectDisposedException)
            _runOnFramework(Relocate);
    }

    private object? LiveTemplate(Guid id)
        => _binding!.Call(M.TmGetTemplate, _templateManager, id);

    private object? LiveProfile(Guid id)
        => _binding!.Get(M.PmProfiles, _profileManager) is IEnumerable profiles
            ? profiles.Cast<object>().FirstOrDefault(p => (Guid)_binding.Get(M.ProfileUniqueId, p)! == id)
            : null;

    //Customize+'s own Dictionary<string, BoneTransform>, taken from a loose template so its generic type needn't be built here
    private object LooseBones(IReadOnlyDictionary<string, BoneTransform> bones)
    {
        var dictionary = (IDictionary)_binding!.Get(M.TemplateBones, _binding.New(M.TemplateNew))!;
        FillBones(dictionary, bones);
        return dictionary;
    }

    private void FillBones(IDictionary target, IReadOnlyDictionary<string, BoneTransform> bones)
    {
        foreach (var (name, bone) in bones)
            target[name] = _reader!.ToBoneTransform(CplusConvert.ToData(bone));
    }

    #endregion

    #region Editor

    CplusEditorState? ICplusEditor.ReadEditor()
    {
        if (!IsReady)
            return default(CplusEditorState);

        try
        {
            var state = ReadEditorState();
            _editorReadFailing = false;
            return state;
        }
        catch (Exception ex)
        {
            //Customize+ gone: its editor with it
            if (ex is ObjectDisposedException)
            {
                OnCallFailed("reading Customize+'s editor", ex);
                return default(CplusEditorState);
            }

            //read every frame: logged once until a read works again
            if (!_editorReadFailing)
                _logger?.Error($"Customize+ bridge: reading Customize+'s editor failed:\n{ex}");
            _editorReadFailing = true;
            return null;
        }
    }

    bool ICplusEditor.IsEditorCharacterFound
        => Read("finding Customize+'s editor character", () => (bool)_binding!.Get(M.EdIsCharacterFound, _editorManager)!, false);

    bool ICplusEditor.EditorHasChanges
        => Read("reading Customize+'s editor", () => (bool)_binding!.Get(M.EdHasChanges, _editorManager)!, false);

    string? ICplusEditor.StartRefusal(Guid template)
    {
        if (!IsReady)
            return CplusEditorRules.StartRefusal(false, FailureReason, default, false, false);

        string? refusal = null;
        var read = Write("checking Customize+'s editor", () =>
        {
            refusal = CplusEditorRules.StartRefusal(true, null, ReadEditorState(), LiveTemplate(template) != null, CurrentPlayer() != null);
            return true;
        });
        return read ? refusal : "Customize+'s editor could not be read, see the log.";
    }

    bool ICplusEditor.OpenEditor(Guid template)
        => Write("opening Customize+'s editor", () =>
            LiveTemplate(template) is { } live && (bool)_binding!.Call(M.EdEnableEditor, _editorManager, live)!);

    object? ICplusEditor.EditorCharacter()
        => Read<object?>("reading Customize+'s editor character", () =>
        {
            var character = _binding!.Get(M.EdCharacter, _editorManager);
            return character != null && (bool)_binding.Get(M.ActorIsValid, character)! ? character : null;
        }, null);

    bool ICplusEditor.PreviewOn(object character)
        => Write("changing Customize+'s editor character", () => PreviewOn(character));

    bool ICplusEditor.PreviewOnPlayer()
        => Write("previewing Customize+'s editor on the own character", () => CurrentPlayer() is { } player && PreviewOn(player));

    bool? ICplusEditor.PushEditorBone(string bone, BoneTransform transform, out Exception? error)
    {
        error = null;
        if (!IsReady)
            return false;

        try
        {
            return (bool)_binding!.Call(M.EdModifyBoneTransform, _editorManager, bone, _reader!.ToBoneTransform(CplusConvert.ToData(transform)))!;
        }
        catch (Exception ex)
        {
            //sent every frame until it works: the caller logs it once
            if (ex is ObjectDisposedException)
                _runOnFramework(Relocate);
            error = ex;
            return null;
        }
    }

    IReadOnlyDictionary<string, BoneTransform>? ICplusEditor.ReadEditorBones()
        => Read<IReadOnlyDictionary<string, BoneTransform>?>("reading Customize+'s editor copy", () => _binding!.Get(M.EdCurrentlyEditedTemplate, _editorManager) is { } copy
            ? _reader!.ReadBones(copy).ToDictionary(x => x.Key, x => CplusConvert.ToBone(x.Value))
            : null, null);

    bool ICplusEditor.SaveEditor(bool asCopy)
        => Write("saving in Customize+'s editor", () =>
        {
            _binding!.Call(M.EdSaveChangesAndDisableEditor, _editorManager, asCopy);
            return true;
        });

    bool ICplusEditor.StopEditor()
        => Write("closing Customize+'s editor", () => (bool)_binding!.Call(M.EdDisableEditor, _editorManager)!);

    private CplusEditorState ReadEditorState()
        => new((bool)_binding!.Get(M.EdIsEditorActive, _editorManager)!, (bool)_binding.Get(M.EdIsEditorPaused, _editorManager)!,
            (Guid)_binding.Get(M.EdCurrentlyEditedTemplateId, _editorManager)!);

    //Customize+ refuses an unchanged character (and an inactive editor, or a paused one); the boxed identifiers compare by value
    private bool PreviewOn(object character)
        => (bool)_binding!.Call(M.EdChangeEditorCharacter, _editorManager, character)!
         || Equals(_binding.Get(M.EdCharacter, _editorManager), character) && ReadEditorState().IsActive;

    /// <summary> Customize+'s identifier of the own character, owning its name; null when no character is logged in. </summary>
    private object? CurrentPlayer()
    {
        var player = _binding!.Call(M.AmGetCurrentPlayer, _actorManager);
        return player != null && (bool)_binding.Get(M.ActorIsValid, player)! ? _binding.Call(M.ActorCreatePermanent, player) : null;
    }

    #endregion
}
