namespace CustomizePlusPlus.Bridge;

/// <summary>
/// Keeps one of our Luna file systems laid out like Customize+'s tree of the same items, and hands the user's moves and renames in
/// it to Customize+. Customize+'s tree stays the truth: after every forwarded change ours is laid out from it again, so a move
/// Customize+ refused goes back. Only items are mirrored; empty folders live in one tree only.
/// </summary>
/// <typeparam name="T"> Template or Profile. </typeparam>
internal sealed class MirrorTree<T> : IDisposable
    where T : class, IFileSystemValue<T>
{
    private readonly BaseFileSystem _fileSystem;
    private readonly LunaLogger _log;
    private readonly Func<IEnumerable<T>> _items;
    private readonly Func<T, string> _cplusPath;
    private readonly Func<T, string> _name;
    private readonly Func<T, int, string, bool> _move;

    //set while we change our own tree, so those changes aren't sent back; and while forwarding, so the tree waits for the last one
    private bool _applying;
    private bool _forwarding;

    /// <param name="items"> The mirrored items that belong in the tree. </param>
    /// <param name="cplusPath"> An item's full path in Customize+'s tree, empty if it has none. </param>
    /// <param name="name"> An item's name, its place at the root when it has no path. </param>
    /// <param name="move"> Move the item, or its ancestor folder that many levels up, to a new path in Customize+'s tree. </param>
    public MirrorTree(BaseFileSystem fileSystem, LunaLogger log, Func<IEnumerable<T>> items, Func<T, string> cplusPath, Func<T, string> name,
        Func<T, int, string, bool> move)
    {
        _fileSystem = fileSystem;
        _log = log;
        _items = items;
        _cplusPath = cplusPath;
        _name = name;
        _move = move;
        _fileSystem.Changed.Subscribe(OnChanged, 0);
    }

    public void Dispose()
        => _fileSystem.Changed.Unsubscribe(OnChanged);

    /// <summary> Lay our tree out like Customize+'s: drop nodes of items that went, place new items, move the rest to their paths. </summary>
    public void Reconcile()
    {
        if (_forwarding || _applying)
            return;

        _applying = true;
        try
        {
            var items = _items().ToList();
            var mirrored = items.ToHashSet();
            foreach (var node in _fileSystem.Root.GetDescendants().OfType<IFileSystemData>().ToList())
            {
                if (node.Value is T item && mirrored.Contains(item))
                    continue;

                if (node.Selected)
                    _fileSystem.Selection.UnselectAll();
                _fileSystem.Delete(node);
            }

            //a second pass settles swaps (A takes B's name while B takes A's), taking a numbered name only if still blocked
            for (var pass = 0; pass < 2; ++pass)
            {
                foreach (var item in items)
                    Place(item, pass == 1);
            }
        }
        finally
        {
            _applying = false;
        }
    }

    private string Target(T item)
        => _cplusPath(item) is { Length: > 0 } path ? path : _name(item).Replace('/', '\\');

    private void Place(T item, bool allowDuplicates)
    {
        var target = Target(item);
        try
        {
            if (item.Node == null)
            {
                var slash = target.LastIndexOf('/');
                var parent = slash < 0 ? _fileSystem.Root : _fileSystem.FindOrCreateAllFolders(target.AsSpan(0, slash));
                _fileSystem.CreateDuplicateDataNode(parent, target.AsSpan(slash + 1), item);
            }
            else if (item.Node.FullPath != target)
            {
                if (allowDuplicates)
                    _fileSystem.RenameAndMoveWithDuplicates(item.Node, target);
                else
                    _fileSystem.RenameAndMove(item.Node, target);
            }
        }
        catch (Exception ex)
        {
            if (allowDuplicates || item.Node == null)
                _log.Error($"Could not place {item.DisplayName} at {target} in {typeof(T).Name} tree: {ex.Message}");
        }
    }

    private void OnChanged(in FileSystemChanged.Arguments arguments)
    {
        if (_applying || _forwarding)
            return;

        switch (arguments.Type)
        {
            case FileSystemChangeType.ObjectRenamed:
            case FileSystemChangeType.ObjectMoved:
                Forward(arguments.ChangedObject, true);
                break;
            case FileSystemChangeType.FolderMerged when arguments.NewParent != null:
                Forward(arguments.NewParent, false);
                break;
            case FileSystemChangeType.PartialMerge when arguments.NewParent != null:
                Forward(arguments.NewParent, false);
                Forward(arguments.ChangedObject, false);
                break;
            case FileSystemChangeType.ObjectRemoved:
                //a removed folder takes its items' nodes along; Customize+ still has the items
                Reconcile();
                break;
        }
    }

    //every item under the node whose path now differs from Customize+'s goes there; a renamed or moved folder goes as one
    private void Forward(IFileSystemNode node, bool asFolder)
    {
        IEnumerable<IFileSystemData> leaves = node switch
        {
            IFileSystemData data       => [data],
            IFileSystemFolder folder => folder.GetDescendants().OfType<IFileSystemData>(),
            _                        => [],
        };
        var moves = leaves
            .Where(leaf => leaf.Value is T item && _cplusPath(item).Length > 0 && _cplusPath(item) != leaf.FullPath)
            .Select(leaf => (Item: (T)leaf.Value, Target: leaf.FullPath))
            .ToList();
        if (moves.Count == 0)
            return;

        _forwarding = true;
        try
        {
            if (asFolder && node is IFileSystemFolder movedFolder)
                ForwardFolder(movedFolder, moves[0].Item, moves[0].Target);

            foreach (var (item, target) in moves)
            {
                if (_cplusPath(item) != target && !_move(item, 0, target))
                    _log.Warning($"Customize+ did not move {item.DisplayName} to {target}.");
            }
        }
        finally
        {
            _forwarding = false;
        }

        Reconcile();
    }

    //Customize+'s folder is found from an item in it: as many levels above the item as the item sits below our folder
    private void ForwardFolder(IFileSystemFolder folder, T item, string target)
    {
        var relative = target[(folder.FullPath.Length + 1)..];
        var oldPath = _cplusPath(item);
        if (!oldPath.EndsWith("/" + relative, StringComparison.Ordinal))
            return;

        _move(item, relative.Count(c => c == '/') + 1, folder.FullPath);
    }
}
