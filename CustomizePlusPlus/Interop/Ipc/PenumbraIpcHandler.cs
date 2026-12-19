using Dalamud.Plugin;
using Dalamud.Plugin.Ipc.Exceptions;
using Newtonsoft.Json.Linq;
using Penumbra.Api.IpcSubscribers;

namespace CustomizePlusPlus.Interop.Ipc;

public sealed class PenumbraIpcHandler : IIpcSubscriber
{
    private readonly Logger _log;
    private readonly ApiVersion _version;
    private readonly IDalamudPluginInterface _pluginInterface;

    private readonly EventSubscriber<JObject, ushort, string> _pcpCreated;
    private readonly EventSubscriber<JObject, string, Guid> _pcpParsed;

    private RegisterSettingsSection? _registerSettingsSection;
    private UnregisterSettingsSection? _unregisterSettingsSection;
    private GetGameObjectResourcePaths? _getGameObjectResourcePaths;
    private ResolveGameObjectPath? _resolveGameObjectPath;

    private readonly IDisposable _penumbraInit;
    private readonly IDisposable _penumbraDisp;

    private const int RequiredMajor = 5;
    private const int RequiredMinor = 8;
    private int CurrentMajor = 0;
    private int CurrentMinor = 0;

    private bool _available = false;
    public bool Available => _available;

    private bool _shownVersionWarning = false;

    public PenumbraIpcHandler(IDalamudPluginInterface pi, Logger log)
    {
        _log = log;
        _version = new ApiVersion(pi);
        _pluginInterface = pi;

        _pcpCreated = CreatingPcp.Subscriber(pi);
        _pcpParsed = ParsingPcp.Subscriber(pi);

        _penumbraInit = Initialized.Subscriber(pi, Initialize);
        _penumbraDisp = Disposed.Subscriber(pi, Disable);

        Initialize();
    }

    public event Action<JObject, ushort, string> PcpCreated
    {
        add => _pcpCreated.Event += value;
        remove => _pcpCreated.Event -= value;
    }

    public event Action<JObject, string, Guid> PcpParsed
    {
        add => _pcpParsed.Event += value;
        remove => _pcpParsed.Event -= value;
    }

    public event Action? DrawSettingsSection;

    public bool CheckApiVersion()
    {
        try
        {
            var (major, minor) = _version.Invoke();
            CurrentMajor = major;
            CurrentMinor = minor;

            var valid = major == RequiredMajor && minor >= RequiredMinor;
            if (!valid && !_shownVersionWarning)
            {
                _shownVersionWarning = true;
                _log.Warning($"Penumbra IPC version is not supported. Required: {RequiredMajor}.{RequiredMinor}+");
            }

            return valid;
        }
        catch
        {
            return false;
        }
    }

    public void Initialize()
    {
        Disable();

        if (!CheckApiVersion())
            return;

        _available = true;
        _pcpCreated.Enable();
        _pcpParsed.Enable();

        _registerSettingsSection = new RegisterSettingsSection(_pluginInterface);
        _unregisterSettingsSection = new UnregisterSettingsSection(_pluginInterface);
        _getGameObjectResourcePaths = new GetGameObjectResourcePaths(_pluginInterface);
        _resolveGameObjectPath = new ResolveGameObjectPath(_pluginInterface);

        _registerSettingsSection.Invoke(DrawSettings);

        _log.Information($"Penumbra IPC initialized. Version {CurrentMajor}.{CurrentMinor}.");
    }

    public void Disable()
    {
        if (!_available)
            return;

        _available = false;
        _pcpCreated.Disable();
        _pcpParsed.Disable();

        try
        {
            _unregisterSettingsSection?.Invoke(DrawSettings);
        }
        catch (IpcNotReadyError ex)
        {
            //it's fine if this isn't available, this might be called AFTER penumbra has been unloaded.
        }
        catch (Exception ex)
        {
            throw;
        }

        _registerSettingsSection = null;
        _unregisterSettingsSection = null;
        _getGameObjectResourcePaths = null;
        _resolveGameObjectPath = null;

        _log.Information("Penumbra IPC disabled.");
    }

    /// <summary>
    /// The game object's loaded resources, actual path (a file path for redirected ones) to the game paths they are loaded for.
    /// Null if Penumbra is unavailable or fails. Call on the framework thread.
    /// </summary>
    public Dictionary<string, HashSet<string>>? GetGameObjectResourcePaths(ushort objectIndex)
    {
        if (!_available || _getGameObjectResourcePaths == null)
            return null;

        try
        {
            var result = _getGameObjectResourcePaths.Invoke(objectIndex);
            return result.Length > 0 ? result[0] : null;
        }
        catch (Exception ex)
        {
            _log.Warning($"Penumbra resource path query failed: {ex.Message}");
            return null;
        }
    }

    /// <summary> Resolves a game path with the collection of the given game object, null if Penumbra is unavailable or fails. </summary>
    public string? ResolveGameObjectPath(string gamePath, int objectIndex)
    {
        if (!_available || _resolveGameObjectPath == null)
            return null;

        try
        {
            return _resolveGameObjectPath.Invoke(gamePath, objectIndex);
        }
        catch (Exception ex)
        {
            _log.Warning($"Penumbra path resolve failed: {ex.Message}");
            return null;
        }
    }

    public void Dispose()
    {
        Disable();
        _pcpCreated.Dispose();
        _pcpParsed.Dispose();
        _penumbraInit.Dispose();
        _penumbraDisp.Dispose();

        _log.Information("Penumbra IPC disposed.");
    }

    private void DrawSettings()
        => DrawSettingsSection?.Invoke();
}
