using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates.Controls;

public sealed class SplitTemplateButton(
    TemplateFileSystem fileSystem,
    TemplateManager templateManager,
    TemplateEditorManager editorManager,
    PopupSystem popupSystem,
    MessageService messageService) : BaseIconButton<AwesomeIcon>
{
    private readonly WeakReference<Template> _template = new(null!);
    private readonly HashSet<string> _ticked = new(StringComparer.Ordinal);
    private List<string> _bones = [];
    private string _name = string.Empty;

    private Template? SelectedTemplate
        => fileSystem.Selection.DataNodes.Count == 1 ? fileSystem.Selection.Selection?.GetValue<Template>() : null;

    public override AwesomeIcon Icon
        => FontAwesomeIcon.Cut;

    public override bool HasTooltip
        => true;

    public override bool Enabled
        => SelectedTemplate is { IsWriteProtected: false, Bones.Count: > 0 };

    public override void DrawTooltip()
    {
        var template = SelectedTemplate;
        if (template == null)
            Im.Text("Select one template to split bones off it."u8);
        else if (template.IsWriteProtected)
            Im.Text("This template is write-protected, so no bones can be taken out of it."u8);
        else if (template.Bones.Count == 0)
            Im.Text("This template has no bone edits."u8);
        else
            Im.Text("Move some bones of the selected template into a new template."u8);
    }

    public override void OnClick()
    {
        if (editorManager.IsEditorActive)
        {
            popupSystem.ShowPopup(PopupSystem.Messages.TemplateEditorActiveWarning);
            return;
        }

        var template = SelectedTemplate;
        if (template == null)
            return;

        _template.SetTarget(template);
        //the bone table's order, as the editor's bone lists use
        _bones = template.Bones.Keys
            .OrderBy(bone => (int)BoneData.GetBoneFamily(bone))
            .ThenBy(BoneData.GetBoneRanking)
            .ThenBy(bone => bone, StringComparer.Ordinal)
            .ToList();
        _ticked.Clear();
        _name = $"{template.Name} (split)";
        Im.Popup.Open("##SplitTemplate"u8);
    }

    protected override void PostDraw()
    {
        using var popup = Im.Popup.Begin("##SplitTemplate"u8);
        if (!popup)
            return;

        //the footer draws with no item spacing or rounding
        using var style = Im.Style.PushDefault();
        if (!_template.TryGetTarget(out var template) || Im.Keyboard.IsPressed(Key.Escape))
        {
            Im.Popup.CloseCurrent();
            return;
        }

        var width = 300 * Im.Style.GlobalScale;
        Im.Item.SetNextWidth(width);
        Im.Input.Text("##SplitTemplateName"u8, ref _name, "New Template Name..."u8, maxLength: 128);

        Im.Text("Moves the ticked bones into a new template and removes them from this one."u8, Im.Color.Get(ImGuiColor.TextDisabled));

        if (Im.Button("Select all"u8))
            _ticked.UnionWith(_bones);
        Im.Line.Same();
        if (Im.Button("None"u8))
            _ticked.Clear();

        var height = Math.Min(_bones.Count, 12) * Im.Style.FrameHeightWithSpacing + Im.Style.WindowPadding.Y * 2;
        using (var child = Im.Child.Begin("##SplitTemplateBones"u8, new Vector2(width, height), true))
        {
            if (child)
            {
                foreach (var bone in _bones)
                {
                    var ticked = _ticked.Contains(bone);
                    if (!Im.Checkbox($"{BoneData.GetBoneDisplayName(bone)}##{bone}", ref ticked))
                        continue;

                    if (ticked)
                        _ticked.Add(bone);
                    else
                        _ticked.Remove(bone);
                }
            }
        }

        var noBones = _ticked.Count == 0;
        var noName = _name.Trim().Length == 0;
        var tooltip = noBones ? "Tick at least one bone." : noName ? "Enter a name for the new template." : $"Move {_ticked.Count} bones into a new template.";
        if (UiHelpers.DrawDisabledButton("Split off", Vector2.Zero, tooltip, noBones || noName))
        {
            Split(template);
            Im.Popup.CloseCurrent();
        }

        Im.Line.Same();
        if (Im.Button("Cancel"u8))
            Im.Popup.CloseCurrent();
    }

    private void Split(Template template)
    {
        try
        {
            templateManager.SplitOff(template, _ticked, _name.Trim());

            //creating the new template selects it
            if (template.Node is { } node)
                fileSystem.Selection.Select(node, true);
        }
        catch (Exception ex)
        {
            messageService.NotificationMessage(ex, $"Could not split template {template.Name}.", NotificationType.Error, false);
        }
    }
}
