using System.Runtime.CompilerServices;
using System.Text.Json;
using CustomizePlusPlus.Configuration.Data;
using Newtonsoft.Json;
using Xunit;

namespace CustomizePlusPlus.Tests.Core;

/// <summary> The one-time take-over from pluginConfigs\CustomizePlus.json. </summary>
public class EarlierPreferencesTests
{
    //an earlier configuration as the fork left it there: Customize+'s own settings next to the preferences ours keeps
    private const string Earlier = """
        {
          "Version": 7,
          "PluginEnabled": false,
          "DebuggingModeEnabled": true,
          "EarlierPreferencesImported": true,
          "DefaultProfile": "00000000-0000-0000-0000-0000000000a1",
          "ChangelogSettings": { "LastSeenVersion": 1, "ChangeLogDisplayType": 0 },
          "UISettings": { "FoldersDefaultOpen": false, "OpenWindowAtStart": true, "IncognitoMode": true, "ViewedMessageWindows": [ "intro" ] },
          "EditorConfiguration": {
            "RootPositionEditingEnabled": true,
            "ShowLiveBones": false,
            "BoneMirroringEnabled": true,
            "PreviewCharacter": { "Type": 1, "PlayerName": "Alice Example", "HomeWorld": 40 },
            "EditorValuesPrecision": 5,
            "EditorMode": 2,
            "SetPreviewToCurrentCharacterOnLogin": true,
            "FavoriteBones": [ "j_mune_l" ],
            "BoneInfluenceColor": { "X": 1.0, "Y": 0.0, "Z": 0.0, "W": 0.5 },
            "OverlayBoneFilter": 1,
            "BoneMapMirrorView": false,
            "PointEditing": true
          },
          "CommandSettings": { "PrintSuccessMessages": false },
          "ProfileApplicationSettings": { "ApplyInLobby": false },
          "IntegrationSettings": { "PenumbraPCPIntegrationEnabled": false },
          "SortMode": "FoldersFirst"
        }
        """;

    [Fact]
    public void Select_TakesOnlyTheFieldsOursKeeps()
    {
        var json = EarlierPreferences.Select(Earlier, out var count);

        Assert.NotNull(json);
        using var taken = JsonDocument.Parse(json!);
        var root = taken.RootElement;
        Assert.Equal(new[] { "DebuggingModeEnabled", "UISettings", "EditorConfiguration", "SortMode" }.Order(),
            root.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(new[] { "OpenWindowAtStart", "IncognitoMode", "ViewedMessageWindows" }.Order(),
            root.GetProperty("UISettings").EnumerateObject().Select(p => p.Name).Order());

        var editor = root.GetProperty("EditorConfiguration").EnumerateObject().Select(p => p.Name).ToList();
        Assert.DoesNotContain("PreviewCharacter", editor);
        Assert.DoesNotContain("SetPreviewToCurrentCharacterOnLogin", editor);
        Assert.Equal(10, editor.Count);
        Assert.Equal(2 + 3 + 10, count);
    }

    [Fact]
    public void Select_ThenPopulate_SetsWhatItHad_AndTheRestStaysDefault()
    {
        var json = EarlierPreferences.Select(Earlier, out _)!;
        using var taken = JsonDocument.Parse(json);
        var editor = new PluginConfiguration.EditorConfigurationEntries();
        var defaults = new PluginConfiguration.EditorConfigurationEntries();

        JsonConvert.PopulateObject(taken.RootElement.GetProperty("EditorConfiguration").GetRawText(), editor);

        Assert.True(editor.RootPositionEditingEnabled);
        Assert.False(editor.ShowLiveBones);
        Assert.Equal(5, editor.EditorValuesPrecision);
        Assert.Equal(new[] { "j_mune_l" }, editor.FavoriteBones);
        Assert.Equal(0.5f, editor.BoneInfluenceColor.W);
        Assert.False(editor.BoneMapMirrorView);
        Assert.True(editor.PointEditing);
        //missing there: the defaults stay
        Assert.Equal(defaults.PointMinimumWeight, editor.PointMinimumWeight);
        Assert.Equal(defaults.HighlightBoneInfluence, editor.HighlightBoneInfluence);
        Assert.Equal(defaults.OverlayBoneFamily, editor.OverlayBoneFamily);
    }

    [Fact]
    public void Select_FindsNothingInAFileWithoutOurFields_OrNoJsonObject()
    {
        Assert.Null(EarlierPreferences.Select("""{ "Version": 7, "PluginEnabled": true, "UISettings": { "FoldersDefaultOpen": true } }""", out var count));
        Assert.Equal(0, count);
        Assert.Null(EarlierPreferences.Select("not json", out _));
        Assert.Null(EarlierPreferences.Select("[ 1, 2 ]", out _));
    }

    [Fact]
    public void ATakeOver_OverAStaleFileOfOurs_LetsTheEarlierFieldsWin_AndKeepsTheRestLoaded()
    {
        //what Load does with a file of ours left from an older run: loaded first, then the earlier preferences over it
        var config = (PluginConfiguration)RuntimeHelpers.GetUninitializedObject(typeof(PluginConfiguration));
        config.UISettings = new PluginConfiguration.UISettingsEntries { OpenWindowAtStart = false, HideWindowInGPose = true };
        config.EditorConfiguration = new PluginConfiguration.EditorConfigurationEntries { ShowLiveBones = true, PointMinimumWeight = 0.7f };

        JsonConvert.PopulateObject(EarlierPreferences.Select(Earlier, out _)!, config);

        Assert.True(config.DebuggingModeEnabled);
        Assert.True(config.UISettings.OpenWindowAtStart);
        Assert.True(config.UISettings.HideWindowInGPose);
        Assert.False(config.EditorConfiguration.ShowLiveBones);
        Assert.Equal(0.7f, config.EditorConfiguration.PointMinimumWeight);
        Assert.False(config.EarlierPreferencesImported); //ours alone: set by the take-over, never read from there
    }
}