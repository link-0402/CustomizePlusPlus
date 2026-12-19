namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Customize+'s settings for our settings window and for the rules that follow them (which actor a profile applies to): read
/// again on every bridge change, once a second (Customize+'s own window changes them without an event) and after each of our
/// changes. Customize+'s defaults while it isn't reachable.
/// </summary>
public sealed class CplusSettings : IDisposable
{
    private readonly CplusBridge _bridge;
    private readonly ICplusSettings _settings;
    private readonly Logger _logger;

    public CplusSettings(CplusBridge bridge, Logger logger)
    {
        _bridge = bridge;
        _settings = bridge;
        _logger = logger;
        _bridge.StateChanged += Refresh;
        _bridge.Tick += Refresh;
        Refresh();
    }

    public void Dispose()
    {
        _bridge.StateChanged -= Refresh;
        _bridge.Tick -= Refresh;
    }

    /// <summary> As last read, or Customize+'s defaults while <see cref="IsLive"/> is false. </summary>
    public CplusSettingsData Current { get; private set; } = CplusSettingsData.Defaults;

    /// <summary> Whether <see cref="Current"/> was read from the running Customize+ (and changes reach it). </summary>
    public bool IsLive { get; private set; }

    public bool this[CplusSetting setting]
        => Current[setting];

    public bool Set(CplusSetting setting, bool value)
        => Done(_settings.SetSetting(setting, value), $"change its setting {setting}");

    public bool SetDeleteModifier(DoubleModifier modifier)
        => Done(_settings.SetDeleteModifier(modifier), "change its template deletion modifier");

    public bool DeletePcpData()
        => Done(_settings.DeletePcpData(), "delete its imported PCP data");

    //a failed read keeps the last one while Customize+ is there; once it's gone, its defaults
    private void Refresh()
    {
        if (_settings.ReadSettings() is { } settings)
        {
            Current = settings;
            IsLive = true;
        }
        else if (!_bridge.IsReady)
        {
            Current = CplusSettingsData.Defaults;
            IsLive = false;
        }
    }

    private bool Done(bool done, string what)
    {
        if (!done)
            _logger.Warning($"Customize+ did not {what} ({_bridge.State}).");
        Refresh();
        return done;
    }
}
