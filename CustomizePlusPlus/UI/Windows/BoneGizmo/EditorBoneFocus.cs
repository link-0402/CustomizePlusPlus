namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// The bone the template editor is pointing at right now: hovered on the bone map or in the bone list, or hovered on screen,
/// and the bones selected for editing, shared by every editor view.
/// </summary>
public sealed class EditorBoneFocus
{
    private readonly BoneSelection _selection = new();
    private string? _hoveredBoneName;
    private int _hoveredFrame = int.MinValue;

    /// <summary> Code name of the primary selected bone, the one the inspector and the gizmo show; null if none. </summary>
    public string? SelectedBoneName => _selection.Primary;

    /// <summary> Every selected bone, in the order they were picked; edits of the primary bone go to all of them. </summary>
    public IReadOnlyList<string> SelectedBones => _selection.Bones;

    public int SelectedCount => _selection.Count;

    /// <summary> Goes up every time the selected bones or the primary change, for views that follow the selection. </summary>
    public int SelectionVersion => _selection.Version;

    public bool IsSelected(string boneName)
        => _selection.Contains(boneName);

    /// <summary> Selects only <paramref name="boneName"/>, or nothing for null. </summary>
    public void Select(string? boneName)
    {
        if (boneName == null)
            _selection.Clear();
        else
            _selection.Only(boneName);
    }

    /// <summary> A click on a bone, see <see cref="BoneSelection.Click(BoneSelection, string, bool, bool, IEnumerable{string}, Func{string, string?})"/>. </summary>
    public void Click(string boneName, bool ctrl, bool shift, IEnumerable<string> shown, Func<string, string?> parentOf)
        => BoneSelection.Click(_selection, boneName, ctrl, shift, shown, parentOf);

    public void Clear()
        => _selection.Clear();

    /// <summary> Drops the selected bones <paramref name="exists"/> rejects. </summary>
    public void Keep(Func<string, bool> exists)
        => _selection.Keep(exists);

    /// <summary> Name of the bone hovered in this frame or the previous one, null if none. </summary>
    /// <remarks> The previous frame counts too because windows draw in their own order. </remarks>
    public string? HoveredBoneName
    {
        get
        {
            var age = Im.State.FrameCount - _hoveredFrame;
            return age is >= 0 and <= 1 ? _hoveredBoneName : null;
        }
    }

    public void Hover(string boneName)
    {
        _hoveredBoneName = boneName;
        _hoveredFrame = Im.State.FrameCount;
    }
}
