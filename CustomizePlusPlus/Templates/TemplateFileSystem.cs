using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;

namespace CustomizePlusPlus.Templates;

/// <summary>
/// The template tree the UI shows: laid out like Customize+'s template tree (<see cref="MirrorTree{T}"/>), with moves and renames
/// made in it handed to Customize+. Nothing of it is saved by Customize++; folder state (expanded, locked) lasts the session.
/// </summary>
public sealed class TemplateFileSystem : BaseFileSystem, IDisposable, IRequiredService
{
    private readonly TemplateManager _templateManager;
    private readonly TemplateChanged _templateChanged;
    private readonly MirrorTree<Template> _tree;

    public TemplateFileSystem(LunaLogger log, TemplateManager templateManager, TemplateChanged templateChanged)
        : base("TemplateFileSystem", log, true)
    {
        _templateManager = templateManager;
        _templateChanged = templateChanged;
        _tree = new MirrorTree<Template>(this, log, () => templateManager.Templates, t => t.CplusPath, t => t.Name, templateManager.MoveInTree);

        _templateManager.TreeChanged += _tree.Reconcile;
        _templateChanged.Subscribe(OnTemplateChanged, TemplateChanged.Priority.TemplateFileSystem);
        _tree.Reconcile();
    }

    //the tree already holds the node: the manager lays it out before it raises Created
    private void OnTemplateChanged(in TemplateChanged.Arguments arguments)
    {
        if (arguments.Type is TemplateChanged.Type.Created && arguments.Template?.Node is { } node)
            Selection.Select(node, true);
    }

    public void Dispose()
    {
        _templateManager.TreeChanged -= _tree.Reconcile;
        _templateChanged.Unsubscribe(OnTemplateChanged);
        _tree.Dispose();
    }
}
