using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CustomizePlusPlus.Configuration.Data;

/// <summary>
/// What Customize++ takes over once from the Customize+ configuration next to ours (pluginConfigs\CustomizePlus.json): the fields
/// <see cref="PluginConfiguration"/> has too, which are the fork's own (kept there while it ran under that name) and the editor and
/// window preferences upstream shares. Everything else there is Customize+'s own setting and stays its own.
/// </summary>
internal static class EarlierPreferences
{
    //ours, not the earlier configuration's: its version, the changelog it saw, and whether the take-over ran
    private static readonly HashSet<string> NotTaken =
    [
        nameof(PluginConfiguration.Version), nameof(PluginConfiguration.ChangelogSettings), nameof(PluginConfiguration.EarlierPreferencesImported),
    ];

    //taken field by field: only the fields ours has
    private static readonly Dictionary<string, Type> Sections = new()
    {
        [nameof(PluginConfiguration.UISettings)] = typeof(PluginConfiguration.UISettingsEntries),
        [nameof(PluginConfiguration.EditorConfiguration)] = typeof(PluginConfiguration.EditorConfigurationEntries),
    };

    /// <summary>
    /// The fields of <paramref name="json"/> to take over, as JSON in our configuration's shape, and how many there are (a section's
    /// fields each count); null when it isn't a JSON object or has none of them.
    /// </summary>
    public static string? Select(string json, out int count)
    {
        count = 0;
        JObject source;
        try
        {
            source = JObject.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        var result = new JObject();
        foreach (var name in SerializedNames(typeof(PluginConfiguration)))
        {
            if (NotTaken.Contains(name) || source[name] is not { } value)
                continue;

            if (!Sections.TryGetValue(name, out var section))
            {
                result[name] = value.DeepClone();
                ++count;
                continue;
            }

            if (value is not JObject fields)
                continue;

            var taken = new JObject();
            foreach (var field in SerializedNames(section))
            {
                if (fields[field] is { } fieldValue)
                    taken[field] = fieldValue.DeepClone();
            }

            if (taken.Count == 0)
                continue;

            result[name] = taken;
            count += taken.Count;
        }

        return count > 0 ? JsonConvert.SerializeObject(result) : null;
    }

    private static IEnumerable<string> SerializedNames(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0 && p.GetCustomAttribute<JsonIgnoreAttribute>() == null)
            .Select(p => p.Name);
}
