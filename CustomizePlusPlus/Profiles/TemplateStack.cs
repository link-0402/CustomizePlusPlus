using CustomizePlusPlus.Templates.Data;

namespace CustomizePlusPlus.Profiles;

/// <summary>
/// Works out which of a profile's templates each bone comes from. Templates apply top to bottom, disabled ones are
/// skipped, and a later template takes the whole bone (its full transform), as <see cref="Armatures.Data.Armature.RebuildBoneTemplateBinding"/> binds them.
/// </summary>
public static class TemplateStack
{
    /// <summary> One row of a profile's template list: the template's bone names and whether the row is ticked. </summary>
    public readonly record struct Layer(IReadOnlyCollection<string> Bones, bool Enabled);

    /// <summary> What one row of the list ends up doing. </summary>
    public sealed class Row
    {
        public bool Enabled { get; init; }

        public int BoneCount { get; init; }

        /// <summary> Bones this row applies, which no later enabled row has. Zero for a disabled row. </summary>
        public int WonCount { get; internal set; }

        /// <summary> Bones later rows take from this one, by the row that takes them. </summary>
        public SortedDictionary<int, List<string>> LostTo { get; } = new();

        /// <summary> Bones this row takes from earlier rows, by the row it takes them from. </summary>
        public SortedDictionary<int, List<string>> TakenFrom { get; } = new();

        /// <summary> Bones this row has but doesn't apply because a later row does. Zero for a disabled row. </summary>
        public int LostCount
            => Enabled ? BoneCount - WonCount : 0;
    }

    /// <summary> What a resolved row was made from: the template, its bone count and its tick. </summary>
    public readonly record struct Snapshot(Template Template, int BoneCount, bool Enabled);

    /// <summary>
    /// Whether a list resolved from <paramref name="resolved"/> still fits the profile's templates: the same templates in the
    /// same order, with the same bone counts and ticks. Doesn't allocate, so it can run every frame; a bone set that changes
    /// without changing its count needs a change event instead.
    /// </summary>
    public static bool StillMatches(IReadOnlyList<Snapshot> resolved, IReadOnlyList<Template> templates, IReadOnlySet<Guid> disabled)
    {
        if (templates.Count != resolved.Count)
            return false;

        for (var i = 0; i < templates.Count; ++i)
        {
            var template = templates[i];
            if (template != resolved[i].Template
             || template.Bones.Count != resolved[i].BoneCount
             || disabled.Contains(template.UniqueId) == resolved[i].Enabled)
                return false;
        }

        return true;
    }

    /// <summary> The row each bone comes from, keyed in the order the bones are first met, like the armature's binding. </summary>
    public static Dictionary<string, int> Winners(IReadOnlyList<Layer> layers)
    {
        var winners = new Dictionary<string, int>();
        for (var i = 0; i < layers.Count; ++i)
        {
            if (!layers[i].Enabled)
                continue;

            foreach (var bone in layers[i].Bones)
                winners[bone] = i;
        }

        return winners;
    }

    /// <summary> Per row: the bones it applies, the ones later rows take from it, and the ones it takes from earlier rows. </summary>
    public static Row[] Resolve(IReadOnlyList<Layer> layers)
    {
        var winners = Winners(layers);
        var rows = new Row[layers.Count];
        for (var i = 0; i < layers.Count; ++i)
            rows[i] = new Row { Enabled = layers[i].Enabled, BoneCount = layers[i].Bones.Count };

        for (var i = 0; i < layers.Count; ++i)
        {
            if (!layers[i].Enabled)
                continue;

            foreach (var bone in layers[i].Bones)
            {
                var winner = winners[bone];
                if (winner == i)
                {
                    ++rows[i].WonCount;
                    continue;
                }

                Add(rows[i].LostTo, winner, bone);
                Add(rows[winner].TakenFrom, i, bone);
            }
        }

        return rows;
    }

    private static void Add(SortedDictionary<int, List<string>> byRow, int row, string bone)
    {
        if (!byRow.TryGetValue(row, out var bones))
            byRow[row] = bones = new List<string>();
        bones.Add(bone);
    }
}
