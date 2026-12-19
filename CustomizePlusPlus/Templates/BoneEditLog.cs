using CustomizePlusPlus.Core.Data;
using System.Collections.Immutable;
using System.Globalization;

namespace CustomizePlusPlus.Templates;

/// <summary> One scalar of a bone's transform; the flags count as 0 (off) or 1 (on). </summary>
//BoneEditLog relies on this order: vectors in X, Y, Z triples first, flags last
internal enum BoneField
{
    TranslationX,
    TranslationY,
    TranslationZ,
    RotationX,
    RotationY,
    RotationZ,
    ScalingX,
    ScalingY,
    ScalingZ,
    ChildScalingX,
    ChildScalingY,
    ChildScalingZ,
    PropagateTranslation,
    PropagateRotation,
    PropagateScale,
    ChildScalingIndependent,
}

internal readonly record struct BoneFieldChange(BoneField Field, float Before, float After);

/// <summary> One edit of one bone in the editing session: every scalar it changed, oldest edit first in a bone's log. </summary>
internal sealed record BoneEditEntry(ImmutableArray<BoneFieldChange> Changes, DateTimeOffset Time);

/// <summary>
/// Per-bone edit logs of an editing session. A log is an immutable list of entries, oldest first; a bone without edits has no log.
/// A bone missing from the template counts as the default transform.
/// </summary>
internal static class BoneEditLog
{
    public const string Arrow = "→";

    //the one empty instance, snapshots compare logs by reference
    public static readonly ImmutableDictionary<string, ImmutableList<BoneEditEntry>> EmptyLogs
        = ImmutableDictionary<string, ImmutableList<BoneEditEntry>>.Empty;

    public static readonly BoneTransformState DefaultState = BoneTransformState.Capture(new BoneTransform());

    public static BoneTransformState StateOf(IReadOnlyDictionary<string, BoneTransformState> bones, string boneName)
        => bones.TryGetValue(boneName, out var state) ? state : DefaultState;

    public static float Get(BoneTransformState state, BoneField field)
        => field switch
        {
            BoneField.TranslationX => state.Translation.X,
            BoneField.TranslationY => state.Translation.Y,
            BoneField.TranslationZ => state.Translation.Z,
            BoneField.RotationX => state.Rotation.X,
            BoneField.RotationY => state.Rotation.Y,
            BoneField.RotationZ => state.Rotation.Z,
            BoneField.ScalingX => state.Scaling.X,
            BoneField.ScalingY => state.Scaling.Y,
            BoneField.ScalingZ => state.Scaling.Z,
            BoneField.ChildScalingX => state.ChildScaling.X,
            BoneField.ChildScalingY => state.ChildScaling.Y,
            BoneField.ChildScalingZ => state.ChildScaling.Z,
            BoneField.PropagateTranslation => state.PropagateTranslation ? 1 : 0,
            BoneField.PropagateRotation => state.PropagateRotation ? 1 : 0,
            BoneField.PropagateScale => state.PropagateScale ? 1 : 0,
            BoneField.ChildScalingIndependent => state.ChildScalingIndependent ? 1 : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

    public static BoneTransformState Set(BoneTransformState state, BoneField field, float value)
        => field switch
        {
            BoneField.TranslationX => state with { Translation = state.Translation with { X = value } },
            BoneField.TranslationY => state with { Translation = state.Translation with { Y = value } },
            BoneField.TranslationZ => state with { Translation = state.Translation with { Z = value } },
            BoneField.RotationX => state with { Rotation = state.Rotation with { X = value } },
            BoneField.RotationY => state with { Rotation = state.Rotation with { Y = value } },
            BoneField.RotationZ => state with { Rotation = state.Rotation with { Z = value } },
            BoneField.ScalingX => state with { Scaling = state.Scaling with { X = value } },
            BoneField.ScalingY => state with { Scaling = state.Scaling with { Y = value } },
            BoneField.ScalingZ => state with { Scaling = state.Scaling with { Z = value } },
            BoneField.ChildScalingX => state with { ChildScaling = state.ChildScaling with { X = value } },
            BoneField.ChildScalingY => state with { ChildScaling = state.ChildScaling with { Y = value } },
            BoneField.ChildScalingZ => state with { ChildScaling = state.ChildScaling with { Z = value } },
            BoneField.PropagateTranslation => state with { PropagateTranslation = value != 0 },
            BoneField.PropagateRotation => state with { PropagateRotation = value != 0 },
            BoneField.PropagateScale => state with { PropagateScale = value != 0 },
            BoneField.ChildScalingIndependent => state with { ChildScalingIndependent = value != 0 },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

    /// <summary>
    /// Without scale propagation the child scaling goes back to its default, as <see cref="BoneTransform.UpdateAttribute"/> does when
    /// propagation turns off, so no hidden child scaling stays behind.
    /// </summary>
    public static BoneTransformState NormalizeChildScaling(BoneTransformState state)
        => state.PropagateScale ? state : state with { ChildScaling = Vector3.One, ChildScalingIndependent = false };

    /// <summary> An entry with one change per scalar that differs, or null when nothing changed. </summary>
    public static BoneEditEntry? Diff(BoneTransformState before, BoneTransformState after, DateTimeOffset time)
    {
        if (before == after)
            return null;

        var changes = ImmutableArray.CreateBuilder<BoneFieldChange>();
        for (var field = BoneField.TranslationX; field <= BoneField.ChildScalingIndependent; field++)
        {
            var from = Get(before, field);
            var to = Get(after, field);
            if (from != to)
                changes.Add(new BoneFieldChange(field, from, to));
        }

        return changes.Count == 0 ? null : new BoneEditEntry(changes.ToImmutable(), time);
    }

    /// <summary>
    /// Appends one entry per bone whose state differs between <paramref name="baseBones"/> and <paramref name="currentBones"/>
    /// (missing = default, both ways). Returns <paramref name="logs"/> itself when no bone changed.
    /// </summary>
    public static ImmutableDictionary<string, ImmutableList<BoneEditEntry>> Sync(
        ImmutableDictionary<string, ImmutableList<BoneEditEntry>> logs,
        IReadOnlyDictionary<string, BoneTransformState> baseBones,
        IReadOnlyDictionary<string, BoneTransformState> currentBones,
        DateTimeOffset time)
    {
        foreach (var boneName in currentBones.Keys.Union(baseBones.Keys))
        {
            var entry = Diff(StateOf(baseBones, boneName), StateOf(currentBones, boneName), time);
            if (entry == null)
                continue;

            var log = logs.TryGetValue(boneName, out var existing) ? existing : ImmutableList<BoneEditEntry>.Empty;
            logs = logs.SetItem(boneName, log.Add(entry));
        }

        return logs;
    }

    /// <summary>
    /// Drops entry <paramref name="index"/> and reverts only what it changed. A field a later entry also changed keeps its live value
    /// (the later edit wins) and that later entry now starts from the removed entry's old value; any other field goes back to the
    /// removed entry's old value, returned in <paramref name="fieldsToWrite"/>. A later change left without effect is dropped, and so
    /// is an entry left without changes.
    /// </summary>
    public static ImmutableList<BoneEditEntry> RemoveEntry(
        ImmutableList<BoneEditEntry> log,
        int index,
        out List<(BoneField Field, float Value)> fieldsToWrite)
    {
        fieldsToWrite = [];
        var entries = log.ToList();
        var removed = entries[index];
        entries.RemoveAt(index);

        foreach (var change in removed.Changes)
        {
            var laterIndex = entries.FindIndex(index, x => x.Changes.Any(c => c.Field == change.Field));
            if (laterIndex < 0)
            {
                fieldsToWrite.Add((change.Field, change.Before));
                continue;
            }

            var later = entries[laterIndex];
            var relinked = later.Changes
                .Select(c => c.Field == change.Field ? c with { Before = change.Before } : c)
                .Where(c => c.Before != c.After)
                .ToImmutableArray();
            entries[laterIndex] = later with { Changes = relinked };
        }

        return entries.Where(x => x.Changes.Length > 0).ToImmutableList();
    }

    /// <summary>
    /// A one-line summary grouped by attribute, e.g. "Scale X 1.000 → 1.200, Y 1.000 → 1.200; Propagate scale on". Rotation uses the
    /// inspector's columns from <paramref name="rotation"/>, or the bone's own axes (<see cref="RotationDisplay.Fallback"/>) without one.
    /// </summary>
    public static string Summarize(BoneEditEntry entry, int precision, RotationDisplay? rotation = null)
    {
        rotation ??= RotationDisplay.Fallback;
        var format = $"F{precision}";
        string Value(float value) => BoneTransform.ForDisplay(value, precision).ToString(format, CultureInfo.InvariantCulture);

        var groups = new List<string>();
        foreach (var group in entry.Changes.GroupBy(x => GroupName(x.Field)))
        {
            var first = group.First().Field;
            if (IsFlag(first))
            {
                groups.AddRange(group.Select(x => $"{group.Key} {(x.After != 0 ? "on" : "off")}"));
                continue;
            }

            var changes = first is >= BoneField.RotationX and <= BoneField.RotationZ
                ? RotationChanges(group, rotation)
                : group.Select(x => (Name: AxisName(x.Field), x.Before, x.After));
            var axes = changes.Select(x => $"{x.Name} {Value(x.Before)} {Arrow} {Value(x.After)}");
            groups.Add($"{group.Key} {string.Join(", ", axes)}");
        }

        return string.Join("; ", groups);
    }

    /// <summary> Rotation changes in the inspector's column order, with its names and signs. </summary>
    private static IEnumerable<(string Name, float Before, float After)> RotationChanges(IEnumerable<BoneFieldChange> changes, RotationDisplay rotation)
    {
        for (var column = 0; column < 3; column++)
        {
            var field = BoneField.RotationX + rotation.StoredComponent(column);
            foreach (var change in changes.Where(x => x.Field == field))
                yield return (rotation.ColumnName(column), rotation.Shown(column, change.Before), rotation.Shown(column, change.After));
        }
    }

    private static bool IsFlag(BoneField field)
        => field >= BoneField.PropagateTranslation;

    private static string GroupName(BoneField field)
        => field switch
        {
            <= BoneField.TranslationZ => "Position",
            <= BoneField.RotationZ => "Rotation",
            <= BoneField.ScalingZ => "Scale",
            <= BoneField.ChildScalingZ => "Child scale",
            BoneField.PropagateTranslation => "Propagate position",
            BoneField.PropagateRotation => "Propagate rotation",
            BoneField.PropagateScale => "Propagate scale",
            _ => "Independent child scale",
        };

    private static string AxisName(BoneField field)
        => ((field - BoneField.TranslationX) % 3) switch { 0 => "X", 1 => "Y", _ => "Z" };
}
