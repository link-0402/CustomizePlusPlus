using Dalamud.Plugin;

namespace CustomizePlusPlus.Core.Services;

/// <summary> Customize++'s own files, all in its pluginConfigs\CustomizePlusPlus folder: Customize+ keeps the templates and profiles. </summary>
public class FilenameService(IDalamudPluginInterface pi) : BaseFilePathProvider(pi)
{
    public new readonly string ConfigDirectory = pi.ConfigDirectory.FullName;

    public readonly string UiConfigurationFile = Path.Combine(pi.ConfigDirectory.FullName, "ui_config.json");

    /// <summary> Customize+'s configuration, next to ours in pluginConfigs: read once for <see cref="Configuration.Data.EarlierPreferences"/>, never written. </summary>
    public readonly string CplusConfigurationFile = Path.Combine(pi.ConfigFile.DirectoryName!, "CustomizePlus.json");

    public override List<IBackupFile> GetBackupFiles()
        =>
        [
            new DefaultBackupFile(ConfigurationFile),
            new DefaultBackupFile(UiConfigurationFile),
        ];
}
