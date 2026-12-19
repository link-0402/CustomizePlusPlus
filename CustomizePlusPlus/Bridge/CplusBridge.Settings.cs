using M = CustomizePlusPlus.Bridge.CplusMembers;

namespace CustomizePlusPlus.Bridge;

/// <summary> Customize+'s settings (<see cref="ICplusSettings"/>), on its live PluginConfiguration. </summary>
public sealed partial class CplusBridge
{
    private bool _settingsReadFailing;

    CplusSettingsData? ICplusSettings.ReadSettings()
    {
        if (!IsReady)
            return null;

        try
        {
            var values = new Dictionary<CplusSetting, bool>();
            foreach (var setting in Enum.GetValues<CplusSetting>())
            {
                var (section, property) = CplusSettingMembers.Of(setting);
                values[setting] = (bool)_binding!.Get(property, SettingsOwner(section))!;
            }

            var deleteModifier = _reader!.ReadDoubleModifier(_binding!.Get(M.UiDeleteModifier, SettingsOwner(M.CfgUiSettings))!);
            _settingsReadFailing = false;
            return new CplusSettingsData(values, deleteModifier);
        }
        catch (Exception ex)
        {
            if (ex is ObjectDisposedException)
            {
                OnCallFailed("reading Customize+'s settings", ex);
                return null;
            }

            //read every second: logged once until a read works again
            if (!_settingsReadFailing)
                _logger?.Error($"Customize+ bridge: reading Customize+'s settings failed:\n{ex}");
            _settingsReadFailing = true;
            return null;
        }
    }

    //each step in the order Customize+'s settings tab takes it for that checkbox
    bool ICplusSettings.SetSetting(CplusSetting setting, bool value)
        => Write($"changing Customize+'s setting {setting}", () =>
        {
            var (section, property) = CplusSettingMembers.Of(setting);
            if (CplusSettingMembers.UiHideFlag(setting) is { } hideFlag)
                _binding!.Set(hideFlag, _uiBuilder, !value);

            _binding!.Set(property, SettingsOwner(section), value);
            var steps = new FollowUps($"Customize+'s setting {setting} is already {value}");
            if (setting == CplusSetting.PenumbraPcpIntegrationEnabled)
                FollowUp(steps, "turning its PCP integration on or off", () => _binding.Call(M.PcpSetEnabled, _pcpService, value));

            FollowUp(steps, "saving its configuration", () => _binding.Call(M.CfgSave, _configuration));

            if (setting == CplusSetting.PluginEnabled)
                FollowUp(steps, "reloading its hooks", () => _binding.Call(M.HkReloadHooks, _hookingService));
            else if (CplusSettingMembers.IsApplicationRule(setting))
                FollowUp(steps, "binding its armatures again", () => _binding.Call(M.AmRebindAllArmatures, _armatureManager));
            return !steps.Failed;
        });

    bool ICplusSettings.SetDeleteModifier(DoubleModifier modifier)
        => Write("changing Customize+'s template deletion modifier", () =>
        {
            _binding!.Set(M.UiDeleteModifier, SettingsOwner(M.CfgUiSettings), _reader!.ToDoubleModifier(modifier));
            var steps = new FollowUps("Customize+'s template deletion modifier is already changed");
            FollowUp(steps, "saving its configuration", () => _binding.Call(M.CfgSave, _configuration));
            return !steps.Failed;
        });

    /// <summary> The steps after a setting was set, and how they went. </summary>
    internal sealed class FollowUps(string alreadySet)
    {
        public string AlreadySet { get; } = alreadySet;

        /// <summary> A step threw: the setting is set, but not everything after it happened. </summary>
        public bool Failed { get; set; }

        /// <summary> A step found Customize+ disposed: the steps after it don't run. </summary>
        public bool Gone { get; set; }
    }

    /// <summary>
    /// A step after the setting is set: a throw is logged with the step, and the steps after it still run, unless Customize+ turned
    /// out disposed (relocated then).
    /// </summary>
    internal void FollowUp(FollowUps steps, string step, Action action)
    {
        if (steps.Gone)
            return;

        try
        {
            action();
        }
        catch (Exception ex)
        {
            steps.Failed = true;
            _logger?.Error($"Customize+ bridge: {steps.AlreadySet}, but {step} failed:\n{ex}");
            if (ex is not ObjectDisposedException)
                return;

            steps.Gone = true;
            _runOnFramework(Relocate);
        }
    }

    bool ICplusSettings.DeletePcpData()
        => Write("deleting Customize+'s imported PCP data", () =>
        {
            _binding!.Call(M.PcpDeleteData, _pcpService);
            return true;
        });

    private object SettingsOwner(CplusMember? section)
        => section == null ? _configuration! : _binding!.Get(section, _configuration)!;
}
