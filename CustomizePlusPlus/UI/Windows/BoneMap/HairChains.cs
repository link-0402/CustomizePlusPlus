// Adapted from Instant Pose (same author) and Brio by Etheirys and contributors, GPL-3.0; see THIRD-PARTY-NOTICES.md
using CustomizePlusPlus.Core.Data;

namespace CustomizePlusPlus.UI.Windows.BoneMap;

/// <summary> One bone of a skeleton for the Hair page: its name, its parent's name, and whether it belongs to the hair's partial skeleton. </summary>
internal readonly record struct HairBone(string Name, string? Parent, bool HairSlot);

/// <summary> One hair chain for the Hair page: its bones from the top down, and the hair bone it branches from (null for a chain that starts the hair). </summary>
internal sealed record HairChain(string? From, IReadOnlyList<string> Bones);

/// <summary>
/// The hair bones of a skeleton as chains, for the bone map's Hair page, Instant Pose's <c>HairChains</c> by bone name. Not by name alone,
/// so a hair mod's own bones show: every bone of the hair's partial skeleton (a human's partial 2: a modded file's name is its disk path,
/// so the slot decides), every bone named as Brio's hair category names them (<c>j_kami_</c>, <c>j_ex_h</c>, <c>j_ex_met_va</c>, in any
/// partial) or in the bone table's Hair family, and every bone under one of those. A chain follows a bone's hair children down while
/// there is one; at a fork the child with the longest run below carries the chain on and each other starts a chain of its own.
/// </summary>
internal static class HairChains
{
    /// <summary> Brio's hair category's name prefixes (<c>BoneCategories.json</c>, "hair"). </summary>
    public static readonly string[] Prefixes = ["j_kami_", "j_ex_h", "j_ex_met_va"];

    /// <summary> Whether <paramref name="bone"/> is named as a hair bone: a hair prefix, or the bone table's Hair family. </summary>
    public static bool HairName(string bone)
        => Prefixes.Any(prefix => bone.StartsWith(prefix, StringComparison.Ordinal)) || BoneData.GetBoneFamily(bone) == BoneData.BoneFamily.Hair;

    /// <summary> Whether <paramref name="bone"/> is a hair bone of <paramref name="skeleton"/> (by name) by the rules above. </summary>
    public static bool IsHair(IReadOnlyDictionary<string, HairBone> skeleton, string bone)
    {
        //no more steps than the skeleton has bones, so a parent loop can't hang it
        string? at = bone;
        for (var steps = 0; at != null && steps <= skeleton.Count; ++steps)
        {
            if (HairName(at))
                return true;
            if (!skeleton.TryGetValue(at, out var datum))
                return false;
            if (datum.HairSlot)
                return true;
            at = datum.Parent;
        }

        return false;
    }

    /// <summary>
    /// The hair's chains, roots first in skeleton order, each followed by the chains branching from it. <paramref name="skeleton"/> is in
    /// skeleton order; a name it lists twice counts as listed first. <paramref name="shows"/> leaves out bones the page doesn't show; a chain
    /// runs on through a bone it leaves out.
    /// </summary>
    public static List<HairChain> Build(IReadOnlyList<HairBone> skeleton, Func<string, bool>? shows = null)
    {
        var byName = new Dictionary<string, HairBone>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var bone in skeleton)
        {
            if (byName.TryAdd(bone.Name, bone))
                order.Add(bone.Name);
        }

        var hair = new HashSet<string>(StringComparer.Ordinal);
        var hairOrder = new List<string>();
        foreach (var bone in order)
        {
            if (IsHair(byName, bone))
            {
                hair.Add(bone);
                hairOrder.Add(bone);
            }
        }

        var children = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var bone in hairOrder)
        {
            if (byName[bone].Parent is { } parent && hair.Contains(parent))
            {
                if (!children.TryGetValue(parent, out var list))
                    children[parent] = list = new List<string>();
                list.Add(bone);
            }
        }

        var chains = new List<HairChain>();
        var below = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bone in hairOrder)
        {
            if (byName[bone].Parent is not { } parent || !hair.Contains(parent))
                Walk(bone, null, children, below, chains, shows);
        }

        return chains;
    }

    private static void Walk(string start, string? from, Dictionary<string, List<string>> children, Dictionary<string, int> below,
        List<HairChain> chains, Func<string, bool>? shows)
    {
        var bones = new List<string>();
        var forks = new List<(string? From, string Child)>();
        for (string? at = start; at != null;)
        {
            if (shows?.Invoke(at) != false)
                bones.Add(at);
            if (!children.TryGetValue(at, out var next) || next.Count == 0)
                break;

            var deepest = next.MaxBy(child => Depth(child, children, below))!;
            //a fork hangs from the last shown bone at or above it
            foreach (var child in next)
            {
                if (child != deepest)
                    forks.Add((bones.LastOrDefault() ?? from, child));
            }

            at = deepest;
        }

        //a chain whose bones are all left out isn't listed; its forks still are
        if (bones.Count > 0)
            chains.Add(new HairChain(from, bones));
        foreach (var (fork, child) in forks)
            Walk(child, fork, children, below, chains, shows);
    }

    /// <summary> How many hair bones run below <paramref name="bone"/> on its longest way down, itself counted. </summary>
    private static int Depth(string bone, Dictionary<string, List<string>> children, Dictionary<string, int> below)
    {
        if (below.TryGetValue(bone, out var known))
            return known;

        var deepest = 0;
        if (children.TryGetValue(bone, out var list))
        {
            foreach (var child in list)
                deepest = Math.Max(deepest, Depth(child, children, below));
        }

        return below[bone] = deepest + 1;
    }
}
