// Copied from Instant Pose (same author), InstantPose/Posing/PoseSelection.cs, itself copied from Instant Edit's Ui/Pose/PoseSelection.cs;
// the click rules come from InstantPose/Posing/BoneTree.cs (Click) and InstantPose/Windows/PoseEditor.cs (Click, Shown)
namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// The bones selected in the template editor, by name, in the order they were picked. The primary bone is the one the inspector and
/// the gizmo show; an edit made to it is made to every selected bone. Pure, so the click rules are tested without ImGui.
/// </summary>
internal sealed class BoneSelection
{
    private readonly List<string> bones = [];
    //the same bones as a set: the map and the overlay ask about every dot every frame
    private readonly HashSet<string> members = new(StringComparer.Ordinal);

    public string? Primary { get; private set; }
    public IReadOnlyList<string> Bones => bones;
    public int Count => bones.Count;

    /// <summary>Goes up each time the selected bones or the primary change, not when a call leaves them as they were.</summary>
    public int Version { get; private set; }

    public bool Contains(string bone) => members.Contains(bone);

    /// <summary>
    /// A click on <paramref name="bone"/> on the map, in the bone list or on the character: alone it selects only the bone,
    /// <paramref name="ctrl"/> adds or removes it, <paramref name="shift"/> selects it with every bone below it that
    /// <paramref name="shown"/> has (Ctrl+Shift adds them). The clicked bone becomes the primary.
    /// </summary>
    /// <param name="shown"> The bones with a dot or a row where the click happened; Shift only picks bones below among these. </param>
    /// <param name="parentOf"> A bone's parent, null for none. </param>
    public static void Click(BoneSelection selection, string bone, bool ctrl, bool shift, IEnumerable<string> shown, Func<string, string?> parentOf)
    {
        if (shift)
            selection.Set(Subtree(bone, shown, parentOf), ctrl, bone);
        else
            selection.Click(bone, ctrl);
    }

    /// <summary> <paramref name="bone"/>, then the bones of <paramref name="shown"/> below it, in <paramref name="shown"/>'s order. </summary>
    public static List<string> Subtree(string bone, IEnumerable<string> shown, Func<string, string?> parentOf)
    {
        var names = new List<string> { bone };
        var seen = new HashSet<string>(StringComparer.Ordinal) { bone };
        foreach (var name in shown)
        {
            if (IsBelow(name, bone, parentOf) && seen.Add(name))
                names.Add(name);
        }

        return names;
    }

    /// <summary> Whether <paramref name="ancestor"/> is above <paramref name="bone"/>, within <see cref="OverlayBoneFilter.MaxAncestorDepth"/> steps. </summary>
    public static bool IsBelow(string bone, string ancestor, Func<string, string?> parentOf)
    {
        var current = parentOf(bone);
        for (var depth = 0; current != null && depth < OverlayBoneFilter.MaxAncestorDepth; ++depth)
        {
            if (string.Equals(current, ancestor, StringComparison.Ordinal))
                return true;

            current = parentOf(current);
        }

        return false;
    }

    /// <summary>
    /// A click on <paramref name="bone"/>: alone it becomes the only selected bone; with
    /// <paramref name="add"/> (Ctrl) it joins the selection as its primary, or leaves it when it was in it.
    /// </summary>
    public void Click(string bone, bool add)
    {
        if (!add)
        {
            Only(bone);
            return;
        }
        Version++;
        if (members.Add(bone))
        {
            bones.Add(bone);
            Primary = bone;
            return;
        }
        members.Remove(bone);
        bones.RemoveAt(bones.FindIndex(name => string.Equals(name, bone, StringComparison.Ordinal)));
        if (string.Equals(Primary, bone, StringComparison.Ordinal))
            Primary = bones.Count > 0 ? bones[^1] : null;
    }

    public void Only(string bone)
    {
        if (bones.Count == 1 && string.Equals(bones[0], bone, StringComparison.Ordinal) && string.Equals(Primary, bone, StringComparison.Ordinal))
            return;
        bones.Clear();
        members.Clear();
        bones.Add(bone);
        members.Add(bone);
        Primary = bone;
        Version++;
    }

    /// <summary>
    /// Selects <paramref name="group"/>: in place of the selection, or with <paramref name="add"/> on top
    /// of it. <paramref name="primary"/> becomes the primary bone when it is selected; otherwise the
    /// primary stays when it is still selected, else it is the group's first bone.
    /// </summary>
    public void Set(IEnumerable<string> group, bool add, string? primary = null)
    {
        string[] before = [.. bones];
        var primaryBefore = Primary;
        if (!add)
        {
            bones.Clear();
            members.Clear();
        }
        foreach (var bone in group)
            if (!string.IsNullOrEmpty(bone) && members.Add(bone))
                bones.Add(bone);
        if (primary != null && Contains(primary))
            Primary = primary;
        else if (Primary == null || !Contains(Primary))
            Primary = bones.Count > 0 ? bones[0] : null;
        if (!string.Equals(Primary, primaryBefore, StringComparison.Ordinal) || !bones.SequenceEqual(before, StringComparer.Ordinal))
            Version++;
    }

    public void Clear()
    {
        if (bones.Count == 0 && Primary == null)
            return;
        bones.Clear();
        members.Clear();
        Primary = null;
        Version++;
    }

    /// <summary>Drops the bones <paramref name="exists"/> rejects, such as bones a rebuilt skeleton lacks.</summary>
    public void Keep(Func<string, bool> exists)
    {
        var removed = bones.RemoveAll(bone => !exists(bone));
        if (removed > 0)
            members.RemoveWhere(bone => !exists(bone));
        if (Primary != null && !Contains(Primary))
            Primary = bones.Count > 0 ? bones[0] : null;
        if (removed > 0)
            Version++;
    }
}
