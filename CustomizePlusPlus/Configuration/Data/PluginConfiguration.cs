using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Core.Services;
using CustomizePlusPlus.UI.Windows;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Dalamud.Configuration;
using Dalamud.Interface.ImGuiNotification;
using Newtonsoft.Json;
using ErrorEventArgs = Newtonsoft.Json.Serialization.ErrorEventArgs;

namespace CustomizePlusPlus.Configuration.Data;

/// <summary>
/// Customize++'s own settings, in its own pluginConfigs\CustomizePlusPlus.json: the editor, overlay and window preferences.
/// Customize+'s settings stay in Customize+'s configuration (<see cref="Bridge.CplusSettings"/>).
/// </summary>
[Serializable]
public class PluginConfiguration : IPluginConfiguration, ISavable
{
    public const int CurrentVersion = Constants.ConfigurationVersion;

    public int Version { get; set; } = CurrentVersion;

    /// <summary> Shows the state monitoring tab. </summary>
    public bool DebuggingModeEnabled { get; set; }

    /// <summary> Whether the preferences of pluginConfigs\CustomizePlus.json were taken over once (<see cref="EarlierPreferences"/>). </summary>
    public bool EarlierPreferencesImported { get; set; }

    [Serializable]
    public class ChangelogSettingsEntries
    {
        public int LastSeenVersion { get; set; } = CPlusChangeLog.LastChangelogVersion;
        public ChangeLogDisplayType ChangeLogDisplayType { get; set; } = ChangeLogDisplayType.New;
    }

    public ChangelogSettingsEntries ChangelogSettings { get; set; } = new();

    [Serializable]
    public class UISettingsEntries
    {
        public DoubleModifier DeleteModifier { get; set; } = new(ModifierHotkey.Control, ModifierHotkey.Shift);

        public bool OpenWindowAtStart { get; set; } = false;

        public bool HideWindowInCutscene { get; set; } = true;

        public bool HideWindowWhenUiHidden { get; set; } = true;

        public bool HideWindowInGPose { get; set; } = false;

        public bool IncognitoMode { get; set; } = false;

        public List<string> ViewedMessageWindows { get; set; } = new();

        /// <summary> The last Customize+ version, other than the tested one, the main window noted once. </summary>
        public string? NotedCplusVersion { get; set; }
    }

    public UISettingsEntries UISettings { get; set; } = new();

    [Serializable]
    public class EditorConfigurationEntries
    {
        /// <summary>
        /// Hides root position from the UI. DOES NOT DISABLE LOADING IT FROM THE CONFIG!
        /// </summary>
        public bool RootPositionEditingEnabled { get; set; } = false;

        public bool ShowLiveBones { get; set; } = true;

        public bool BoneMirroringEnabled { get; set; } = false;

        public int EditorValuesPrecision { get; set; } = 3;

        public BoneAttribute EditorMode { get; set; } = BoneAttribute.Position;

        public HashSet<string> FavoriteBones { get; set; } = new();

        /// <summary>
        /// Makes the area of the preview character that the hovered or selected bone moves glow.
        /// </summary>
        public bool HighlightBoneInfluence { get; set; } = true;

        /// <summary>
        /// Color of the bone influence glow, alpha is its strength.
        /// </summary>
        public Vector4 BoneInfluenceColor { get; set; } = BoneInfluenceMath.DefaultColor;

        /// <summary>
        /// Which bones the on-screen overlay draws dots for on the preview character.
        /// </summary>
        public OverlayBoneFilterMode OverlayBoneFilter { get; set; } = OverlayBoneFilterMode.Main;

        /// <summary>
        /// Family shown while <see cref="OverlayBoneFilter"/> is <see cref="OverlayBoneFilterMode.Area"/>.
        /// </summary>
        public BoneData.BoneFamily OverlayBoneFamily { get; set; } = BoneData.BoneFamily.Spine;

        /// <summary>
        /// The bone map shows the character's left side on the left, as in a mirror; off shows it as seen from the front.
        /// </summary>
        public bool BoneMapMirrorView { get; set; } = true;

        /// <summary>
        /// The on-screen gizmo edits a point picked on the preview character's mesh, every bone around it following by its share,
        /// instead of the selected bone.
        /// </summary>
        public bool PointEditing { get; set; } = false;

        /// <summary>
        /// Minimum weight of point editing, 0 to 1: bones weighted at the picked point at least this much follow it. A new name, so a
        /// saved falloff radius of the old point editing is never read as a weight.
        /// </summary>
        public float PointMinimumWeight { get; set; } = PointEditMath.DefaultMinimumWeight;
    }

    public EditorConfigurationEntries EditorConfiguration { get; set; } = new();

    [JsonConverter(typeof(SortModeConverter))]
    [JsonProperty(Order = int.MaxValue)]
    public ISortMode SortMode { get; set; } = ISortMode.FoldersFirst;

    [JsonIgnore]
    public LunaUiConfiguration LunaUiConfiguration { get; internal set; }

    [JsonIgnore]
    private readonly SaveService _saveService;

    [JsonIgnore]
    private readonly MessageService _messageService;

    public PluginConfiguration(
        SaveService saveService,
        MessageService messageService,
        LunaUiConfiguration lunaUiConfiguration)
    {
        _saveService = saveService;
        _messageService = messageService;
        LunaUiConfiguration = lunaUiConfiguration;

        Load();
    }

    /// <summary>
    /// Reads the saved settings over the defaults, then, once (<see cref="EarlierPreferencesImported"/>), the preferences of the
    /// Customize+ configuration next to it over those (<see cref="EarlierPreferences"/>): a file of ours may be left from an older run.
    /// </summary>
    public void Load()
    {
        static void HandleDeserializationError(object? sender, ErrorEventArgs errorArgs)
        {
            CustomizePlusPlus.Logger.Error(
                $"Error parsing configuration at {errorArgs.ErrorContext.Path}, using the default:\n{errorArgs.ErrorContext.Error}");
            errorArgs.ErrorContext.Handled = true;
        }

        if (File.Exists(_saveService.FileNames.ConfigurationFile))
        {
            try
            {
                var text = File.ReadAllText(_saveService.FileNames.ConfigurationFile);
                JsonConvert.PopulateObject(text, this, new JsonSerializerSettings { Error = HandleDeserializationError });
            }
            catch (Exception ex)
            {
                _messageService.NotificationMessage(ex,
                    "Error reading configuration, reverting to default.",
                    "Error reading configuration", NotificationType.Error);
            }
        }

        if (!EarlierPreferencesImported)
            ImportEarlierPreferences(new JsonSerializerSettings { Error = HandleDeserializationError });
    }

    //read only: pluginConfigs\CustomizePlus.json is Customize+'s file, never written from here
    private void ImportEarlierPreferences(JsonSerializerSettings settings)
    {
        var path = _saveService.FileNames.CplusConfigurationFile;
        try
        {
            //fields present there win over what was loaded; a missing file has nothing to take over
            if (File.Exists(path) && EarlierPreferences.Select(File.ReadAllText(path), out var count) is { } preferences)
            {
                JsonConvert.PopulateObject(preferences, this, settings);
                CustomizePlusPlus.Logger.Information($"Took over {count} preferences from {path}.");
            }

            EarlierPreferencesImported = true;
            Save(); //ours: the next start reads it, not Customize+'s
        }
        catch (Exception ex)
        {
            CustomizePlusPlus.Logger.Warning($"Taking over the preferences from {path} failed, using the defaults:\n{ex}");
        }
    }

    public string ToFilePath(FilenameService fileNames)
        => fileNames.ConfigurationFile;

    public void Save(Stream stream)
    {
        //todo: replace with Utf8JsonWriter
        using var writer = new StreamWriter(stream, null, -1, true); //stream should be left open as per luna docs
        using var jWriter = new JsonTextWriter(writer);
        jWriter.Formatting = Formatting.Indented;
        var serializer = new JsonSerializer { Formatting = Formatting.Indented };
        serializer.Serialize(jWriter, this);
    }

    public void Save()
        => _saveService.DelaySave(this);

    /// <summary> Convert SortMode Types to their name. </summary>
    private class SortModeConverter : JsonConverter<ISortMode>
    {
        public override void WriteJson(JsonWriter writer, ISortMode? value, JsonSerializer serializer)
        {
            value ??= ISortMode.FoldersFirst;
            serializer.Serialize(writer, value.GetType().Name);
        }

        public override ISortMode ReadJson(JsonReader reader, Type objectType, ISortMode? existingValue, bool hasExistingValue,
            JsonSerializer serializer)
        {
            if (serializer.Deserialize<string>(reader) is { } name)
                return ISortMode.Valid.GetValueOrDefault(name, existingValue ?? ISortMode.FoldersFirst);

            return existingValue ?? ISortMode.FoldersFirst;
        }
    }
}
