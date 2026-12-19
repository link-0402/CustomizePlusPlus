using CustomizePlusPlus.Armatures.Services;
using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Templates;
using Dalamud.Plugin;
using System.Text;

namespace CustomizePlusPlus.Core.Services;

//Based on Penumbra's support log
public class SupportLogBuilderService
{
    private readonly PluginConfiguration _configuration;
    private readonly TemplateManager _templateManager;
    private readonly ProfileManager _profileManager;
    private readonly PreviewSkeleton _previewSkeleton;
    private readonly IDalamudPluginInterface _dalamudPluginInterface;
    private readonly CplusBridge _bridge;
    private readonly CplusSettings _cplusSettings;

    public SupportLogBuilderService(
        PluginConfiguration configuration,
        TemplateManager templateManager,
        ProfileManager profileManager,
        PreviewSkeleton previewSkeleton,
        IDalamudPluginInterface dalamudPluginInterface,
        CplusBridge bridge,
        CplusSettings cplusSettings)
    {
        _configuration = configuration;
        _templateManager = templateManager;
        _profileManager = profileManager;
        _previewSkeleton = previewSkeleton;
        _dalamudPluginInterface = dalamudPluginInterface;
        _bridge = bridge;
        _cplusSettings = cplusSettings;
    }

    public string BuildSupportLog()
    {
        var sb = new StringBuilder(102400); //it's fair to assume this will very often be quite large
        sb.AppendLine("**Settings**");
        sb.Append($"> **`Plugin Version:                 `** {VersionHelper.Version} ({_dalamudPluginInterface.Manifest.InternalName})\n");
        sb.Append($"> **`Commit Hash:                    `** {ThisAssembly.Git.Commit}+{ThisAssembly.Git.Sha}\n");
        sb.Append($"> **`Trusted build:                  `** {VersionHelper.IsTrustedBuild(_dalamudPluginInterface)}\n");
        sb.Append($"> **`Installation source:            `** {VersionHelper.GetInstallationSource(_dalamudPluginInterface)}\n");
        sb.AppendLine("**Settings -> Editor Settings**");
        sb.Append($"> **`Root editing:                   `** {_configuration.EditorConfiguration.RootPositionEditingEnabled}\n");
        sb.AppendLine("**Customize+**");
        sb.Append($"> **`Bridge:                         `** {_bridge.State} {_bridge.Version?.ToString() ?? string.Empty}{(_bridge.FailureReason is { } reason ? $" ({reason})" : string.Empty)}\n");
        sb.Append($"> **`Settings read:                  `** {_cplusSettings.IsLive}\n");
        sb.Append($"> **`Plugin enabled:                 `** {_cplusSettings[CplusSetting.PluginEnabled]}\n");
        sb.Append($"> **`Root editing:                   `** {_cplusSettings[CplusSetting.RootPositionEditingEnabled]}\n");
        sb.AppendLine("**Customize+ -> Profile application**");
        sb.Append($"> **`Character window:               `** {_cplusSettings[CplusSetting.ApplyInCharacterWindow]}\n");
        sb.Append($"> **`Try On:                         `** {_cplusSettings[CplusSetting.ApplyInTryOn]}\n");
        sb.Append($"> **`Cards:                          `** {_cplusSettings[CplusSetting.ApplyInCards]}\n");
        sb.Append($"> **`Inspect:                        `** {_cplusSettings[CplusSetting.ApplyInInspect]}\n");
        sb.Append($"> **`Lobby:                          `** {_cplusSettings[CplusSetting.ApplyInLobby]}\n");
        sb.AppendLine("**Dalamud**");
        sb.Append($"> **`Dalamud Version:                `** {_dalamudPluginInterface.GetDalamudVersion().Version}\n");
        sb.Append($"> **`Branch:                         `** {_dalamudPluginInterface.GetDalamudVersion().BetaTrack ?? "Release"}\n");
        sb.AppendLine("**Relevant plugins**");
        GatherRelevantPlugins(sb);
        sb.AppendLine("**Customize+ -> Integrations**");
        sb.Append($"> **`Penumbra (PCP):                 `** {_cplusSettings[CplusSetting.PenumbraPcpIntegrationEnabled]}\n");
        sb.AppendLine("**Templates**");
        sb.Append($"> **`Count:                          `** {_templateManager.Templates.Count}\n");
        foreach (var template in _templateManager.Templates)
        {
            sb.Append($">   > **`{template.ToString(),-32}`**\n");
        }
        sb.AppendLine("**Profiles**");
        sb.Append($"> **`Default profile:                `** {_profileManager.DefaultProfile?.ToString() ?? "None"}\n");
        sb.Append($"> **`Default local player profile:   `** {_profileManager.DefaultLocalPlayerProfile?.ToString() ?? "None"}\n");
        sb.Append($"> **`Count:                          `** {_profileManager.Profiles.Count}\n");
        foreach (var profile in _profileManager.Profiles)
        {
            sb.Append($">   > =====\n");
            sb.Append($">   > **`{profile.ToString(),-32}`*\n");
            sb.Append($">   > **`Name:                       `** {profile.Name.Incognify()}\n");
            sb.Append($">   > **`Type:                       `** {profile.ProfileType} \n");
            sb.Append($">   > **`Characters:             `** {string.Join(',', profile.Characters.Select(x => x.Incognito(null)))}\n");
            sb.Append($">   > **`Templates:`**\n");
            sb.Append($">   >   > **`Count:                  `** {profile.Templates.Count}\n");
            foreach (var template in profile.Templates)
            {
                sb.Append($">   >   > **`{template.ToString(),-32}`**\n");

                if (profile.DisabledTemplates.Contains(template.UniqueId))
                    sb.Append($">   >   >   >  **`Disabled`**\n");
            }
            sb.Append($">   > =====\n");
        }
        sb.AppendLine("**Preview skeleton**");
        if (_previewSkeleton.Armature is { } armature)
        {
            sb.Append($">   > **`{armature.ToString(),-32}`**\n");
            sb.Append($">   > **`Actor:                      `** {armature.ActorIdentifier.Incognito(null) ?? "None"}\n");
            sb.Append($">   > **`Built:                      `** {armature.IsBuilt}\n");
            sb.Append($">   > **`Visible:                    `** {armature.IsVisible}\n");
            sb.Append($">   > **`Last seen:                  `** {armature.LastSeen}\n");
        }
        else
        {
            sb.Append($">   > **`None`**\n");
        }
        return sb.ToString();
    }


    private void GatherRelevantPlugins(StringBuilder sb)
    {
        ReadOnlySpan<string> relevantPlugins =
        [
            "MareSynchronos", "Ktisis", "Brio", "DynamicBridge", "SimpleHeels",
            "IllusioVitae", "LoporritSync", "AQuestReborn", "RoleplayingVoiceDalamud", "AetherRemote",
            "CustomizePlus", "CharacterSelectPlugin", "Sundouleia"
        ];
        var plugins = _dalamudPluginInterface.InstalledPlugins
            .GroupBy(p => p.InternalName)
            .ToDictionary(g => g.Key, g =>
            {
                var item = g.OrderByDescending(p => p.IsLoaded).ThenByDescending(p => p.Version).First();
                return (item.IsLoaded, item.Version, item.Name);
            });
        foreach (var plugin in relevantPlugins)
        {
            if (plugins.TryGetValue(plugin, out var data))
                sb.Append($"> **`{data.Name + ':',-32}`** {data.Version}{(data.IsLoaded ? string.Empty : " (Disabled)")}\n");
        }
    }
}
