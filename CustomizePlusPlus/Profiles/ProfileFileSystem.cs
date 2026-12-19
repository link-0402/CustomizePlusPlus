using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Events;

namespace CustomizePlusPlus.Profiles;

/// <summary>
/// The profile tree the UI shows: laid out like Customize+'s profile tree (<see cref="MirrorTree{T}"/>), with moves and renames
/// made in it handed to Customize+. Temporary profiles are not in it. Nothing of it is saved by Customize++.
/// </summary>
public sealed class ProfileFileSystem : BaseFileSystem, IDisposable
{
    private readonly ProfileManager _profileManager;
    private readonly ProfileChanged _profileChanged;
    private readonly MirrorTree<Profile> _tree;

    public ProfileFileSystem(
        LunaLogger log,
        ProfileManager profileManager,
        ProfileChanged profileChanged)
        : base("ProfileFileSystem", log, true)
    {
        _profileManager = profileManager;
        _profileChanged = profileChanged;
        _tree = new MirrorTree<Profile>(this, log, () => profileManager.Profiles.Where(p => !p.IsTemporary), p => p.CplusPath, p => p.Name,
            profileManager.MoveInTree);

        _profileManager.TreeChanged += _tree.Reconcile;
        _profileChanged.Subscribe(OnProfileChange, ProfileChanged.Priority.ProfileFileSystem);
        _tree.Reconcile();
    }

    public void Dispose()
    {
        _profileManager.TreeChanged -= _tree.Reconcile;
        _profileChanged.Unsubscribe(OnProfileChange);
        _tree.Dispose();
        Selection.Dispose();
    }

    //the tree already holds the node: the manager lays it out before it raises Created
    private void OnProfileChange(in ProfileChanged.Arguments arguments)
    {
        if (arguments.Type is ProfileChanged.Type.Created && arguments.Profile?.Node is { } node)
            Selection.Select(node, true);
    }
}
