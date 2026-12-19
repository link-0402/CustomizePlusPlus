using CustomizePlusPlus.Bridge;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;
using Dalamud.Interface.Utility;
using LinkUi;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public class TemplatePanel : IPanel, IDisposable
{
    private readonly TemplateFileSystem _fileSystem;
    private readonly TemplateManager _manager;
    private readonly BoneEditorPanel _boneEditor;
    private readonly PluginConfiguration _configuration;
    private readonly CplusSettings _cplusSettings;
    private readonly MultiTemplatePanel _multiTemplatePanel;
    private readonly FrameworkManager _frameworkManager;
    private readonly TemplateEditorManager _editorManager;

    private readonly TemplateEditorEvent _editorEvent;

    private string? _newName;
    private Template? _changedTemplate;

    /// <summary>
    /// Set to true if we received OnEditorEvent EditorEnableRequested and waiting for selector value to be changed.
    /// </summary>
    private bool _isEditorEnablePending = false;

    public ReadOnlySpan<byte> Id
        => "TemplatePanel"u8;

    public TemplatePanel(
        TemplateFileSystem fileSystem,
        TemplateManager manager,
        BoneEditorPanel boneEditor,
        PluginConfiguration configuration,
        CplusSettings cplusSettings,
        TemplateEditorEvent editorEvent,
        MultiTemplatePanel multiTemplatePanel,
        FrameworkManager frameworkManager,
        TemplateEditorManager editorManager)
    {
        _fileSystem = fileSystem;
        _manager = manager;
        _boneEditor = boneEditor;
        _configuration = configuration;
        _cplusSettings = cplusSettings;
        _multiTemplatePanel = multiTemplatePanel;
        _frameworkManager = frameworkManager;
        _editorManager = editorManager;

        _editorEvent = editorEvent;

        _editorEvent.Subscribe(OnEditorEvent, TemplateEditorEvent.Priority.TemplatePanel);

        fileSystem.Selection.Changed += SelectorSelectionChanged;
    }

    private Template Selection
        => (Template)_fileSystem.Selection.Selection!.Value;

    public void Draw()
    {
        DrawHeldEdits();

        if (_fileSystem.Selection.OrderedNodes.Count > 1)
        {
            _multiTemplatePanel.Draw();
            return;
        }

        DrawPanel();
    }

    public void Dispose()
    {
        _editorEvent.Unsubscribe(OnEditorEvent);
    }

    private void DrawPanel()
    {
        if (_fileSystem.Selection.Selection is null)
            return;

        using (var disabled = Im.Disabled(Selection.IsWriteProtected))
        {
            DrawBasicSettings();
        }

        _boneEditor.Draw();
    }

    private (bool isEditorAllowed, bool isEditorActive) CanToggleEditor()
    {
        return ((_fileSystem.Selection.Selection is not null ? !Selection.IsWriteProtected : false) || _cplusSettings[CplusSetting.PluginEnabled], _boneEditor.IsEditorActive);
    }

    private void DrawBasicSettings()
    {
        DrawTemplateNameControl();
        DrawEditorToggle();
    }

    private void DrawTemplateNameControl()
    {
        var name = _newName ?? Selection.Name;

        if (!_configuration.UISettings.IncognitoMode)
        {
            if (Ui.LabeledInput("Template Name", "##Name", ref name, 128))
            {
                _newName = name;
                _changedTemplate = Selection;
            }

            if (Im.Item.DeactivatedAfterEdit && _changedTemplate != null)
            {
                _manager.Rename(_changedTemplate, name);
                _newName = null;
                _changedTemplate = null;
            }
        }
        else
        {
            Ui.PropertyRow("Template Name");
            Im.Text(Selection.Incognito);
        }
    }

    private void DrawEditorToggle()
    {
        (bool isEditorAllowed, bool isEditorActive) = CanToggleEditor();

        Ui.PropertyRow("Bone Editor");
        var width = MathF.Min(180 * ImGuiHelpers.GlobalScale, Im.ContentRegion.Available.X);
        if (!isEditorActive)
        {
            //drawn disabled when write protected too: the caller's disabled scope doesn't dim LinkUi's own colours
            //Customize+ previews the edit: its editor must be free and the template its own
            var blocked = StartBlock(Selection) != null;
            if (_editorManager.HeldEditsOf(Selection.UniqueId) is { } held)
            {
                //a plain start would leave the held edits behind: they are resumed or discarded first
                if (Ui.PrimaryButton($"Resume unsaved edits ({held.Changes.Count})", enabled: !blocked, width: width))
                    _editorManager.ResumeHeldEdits(Selection.UniqueId);
                Ui.Tooltip("Start the bone editor with the edits kept from a session Customize+ closed, as one undo step");
                Im.Line.Same();
                if (Ui.DangerButton("Discard"))
                    _editorManager.DiscardHeldEdits(Selection.UniqueId);
            }
            else
            {
                if (Ui.PrimaryButton("Start bone editing", enabled: !blocked, width: width))
                    _boneEditor.EnableEditor(Selection);
                Ui.Tooltip("Toggle the bone editor for this template");
            }

            if ((_boneEditor.StartRefusal(Selection) ?? _boneEditor.LastStartFailure) is { } reason)
                Im.Text(reason);
            //a save Customize+'s editor closed under: the edits are held
            if (_editorManager.LastSaveFailure is { } saveFailure)
                Im.TextWrapped(saveFailure);
        }
        else if (UiHelpers.DrawDisabledButton("Finish bone editing", new Vector2(width, 0),
            "Toggle the bone editor for this template", !isEditorAllowed))
        {
            _boneEditor.DisableEditor();
        }
    }

    /// <summary> Why the editor can't start on <paramref name="template"/> now, the checks of the start button; null if it can. </summary>
    private string? StartBlock(Template template)
    {
        if (_boneEditor.IsEditorActive)
            return "Finish the open bone editing first.";
        //the start button's own condition: the toggle is allowed (CanToggleEditor) and the template isn't write protected
        var allowed = !template.IsWriteProtected || _cplusSettings[CplusSetting.PluginEnabled];
        if (!allowed || template.IsWriteProtected)
            return "The template is write protected.";

        return _boneEditor.StartRefusal(template);
    }

    /// <summary>
    /// The unsaved edits of sessions Customize+ ended from outside, one per template: resumed on their template (one undo step) or
    /// discarded here.
    /// </summary>
    private void DrawHeldEdits()
    {
        foreach (var held in _editorManager.AllHeldEdits.ToList())
        {
            using var id = Im.Id.Push(held.TemplateId.ToString());
            var template = _manager.GetTemplate(held.TemplateId);
            var name = _configuration.UISettings.IncognitoMode ? template?.Incognito ?? "a template" : template?.Name ?? held.TemplateName;
            Ui.Banner($"##held-edits-{held.TemplateId}", Severity.Warning,
                $"Unsaved edits of {name} ({held.Changes.Count} bones) are kept: {held.Reason}");

            var block = template == null ? "Customize+ no longer has this template." : StartBlock(template);
            if (Ui.PrimaryButton("Resume editing", enabled: block == null))
            {
                if (template!.Node is { } node && (_fileSystem.Selection.Selection == null || Selection != template))
                    _fileSystem.Selection.Select(node, true);
                _editorManager.ResumeHeldEdits(held.TemplateId);
            }
            Ui.Tooltip("Start the bone editor on the template again, with these edits on top of it as one undo step");

            Im.Line.Same();
            if (Ui.DangerButton("Discard"))
                _editorManager.DiscardHeldEdits(held.TemplateId);

            if (block != null)
                Im.TextWrapped(block);

            Im.Separator();
        }
    }
    private void SelectorSelectionChanged()
    {
        if (!_isEditorEnablePending)
            return;

        _isEditorEnablePending = false;

        //Ugly hack because selection isn't yet changed at the time this is executed.
        //I don't like it, but I'm dealing with rewriting the entire UI right now, this isn't a priority.
        _frameworkManager.RegisterDelayed("editorenable", () => _boneEditor.EnableEditor(Selection), TimeSpan.FromMilliseconds(500));
    }

    private void OnEditorEvent(in TemplateEditorEvent.Arguments args)
    {
        var (type, template) = args;
        if (type != TemplateEditorEvent.Type.EditorEnableRequestedStage2)
            return;

        if (template == null)
            return;

        (bool isEditorAllowed, bool isEditorActive) = CanToggleEditor();

        if (!isEditorAllowed || isEditorActive)
            return;

        if (_fileSystem.Selection.Selection == null || Selection != template)
        {
            _isEditorEnablePending = true;

            _fileSystem.Selection.Select(template.Node!, true);
        }
        else
            _boneEditor.EnableEditor(Selection);
    }
}
