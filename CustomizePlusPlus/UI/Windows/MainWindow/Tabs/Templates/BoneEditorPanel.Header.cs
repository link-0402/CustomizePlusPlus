using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using LinkUi;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private const string RiskyAttributeTooltip = "May have unintended effects. Edit at your own risk!";

    private bool DrawEditorHeader()
    {
        //first row: what the gizmo edits, the history buttons and the precision; second row: the view options.
        //each item goes on the line when it fits, else on the next, so the header wraps at narrow widths
        var modeChanged = DrawModeSwitch();

        Im.Line.Same();
        DrawHistoryButtons();

        var precisionWidth = 150 * ImGuiHelpers.GlobalScale;
        SameLineIfFits(precisionWidth);
        DrawPrecisionSlider(precisionWidth);

        if (modeChanged)
        {
            _configuration.EditorConfiguration.EditorMode = _editingAttribute;
            _configuration.Save();
        }

        using (var disabled = Im.Disabled(!_isUnlocked))
        {
            if (CtrlHelper.Checkbox("Show Live Bones", ref _isShowLiveBones))
            {
                _configuration.EditorConfiguration.ShowLiveBones = _isShowLiveBones;
                _configuration.Save();
            }
            CtrlHelper.AddHoverText($"If selected, present for editing all bones found in the game data,\nelse show only bones for which the profile already contains edits.");

            SameLineIfFits(CheckboxWidth("Mirror Mode"));
            using (var disabledMirrorMode = Im.Disabled(!_isShowLiveBones))
            {
                if (CtrlHelper.Checkbox("Mirror Mode", ref _isMirrorModeEnabled))
                {
                    _configuration.EditorConfiguration.BoneMirroringEnabled = _isMirrorModeEnabled;
                    _configuration.Save();
                }
                CtrlHelper.AddHoverText($"Bone changes will be reflected from left to right and vice versa");
            }
        }

        SameLineIfFits(CheckboxWidth("Highlight Influence"));
        var highlightInfluence = _configuration.EditorConfiguration.HighlightBoneInfluence;
        if (CtrlHelper.Checkbox("Highlight Influence", ref highlightInfluence))
        {
            _configuration.EditorConfiguration.HighlightBoneInfluence = highlightInfluence;
            _configuration.Save();
        }
        CtrlHelper.AddHoverText("Make the area of the character that the hovered or selected bone moves glow.");

        SameLineIfFits(OverlayFilterComboWidth + Im.Style.ItemInnerSpacing.X + Im.Font.CalculateSize("On character"u8).X);
        DrawOverlayFilterCombo();

        return true;
    }

    /// <summary> Position, Rotation and Scale as one segmented switch. True when the mode changed. </summary>
    private bool DrawModeSwitch()
    {
        var changed = DrawModeSegment("Position##editMode", BoneAttribute.Position, RiskyAttributeTooltip);
        Im.Line.SameInner();
        changed |= DrawModeSegment("Rotation##editMode", BoneAttribute.Rotation, RiskyAttributeTooltip);
        Im.Line.SameInner();
        changed |= DrawModeSegment("Scale##editMode", BoneAttribute.Scale, null);
        return changed;
    }

    private bool DrawModeSegment(string label, BoneAttribute mode, string? tooltip)
    {
        var on = _editingAttribute == mode;
        var clicked = Ui.ToggleButton(label, ref on);
        if (tooltip != null)
            Ui.Tooltip(tooltip);

        //a click on the active segment keeps it active
        if (!clicked || _editingAttribute == mode)
            return false;

        _editingAttribute = mode;
        return true;
    }

    private void DrawHistoryButtons()
    {
        if (Ui.IconButton("UndoBone", FontAwesomeIcon.Undo, "Undo (Ctrl+Z)", _editorManager.CanUndo))
            _editorManager.Undo();

        Im.Line.SameInner();
        if (Ui.IconButton("RedoBone", FontAwesomeIcon.Redo, "Redo (Ctrl+Y)", _editorManager.CanRedo))
            _editorManager.Redo();

        Im.Line.SameInner();
        if (Ui.IconButton("BoneClipboard", FontAwesomeIcon.Clipboard, "Copy or import the edited bones of one bone family"))
            Im.Popup.Open("##BoneClipboard"u8);
        DrawClipboardPopup();
    }

    private void DrawPrecisionSlider(float width)
    {
        //the slider is continuous: the value is rounded to whole places and saved only when that changes
        var precision = (float)_precision;
        Im.Item.SetNextWidth(width);
        if (Ui.Slider("##Precision", ref precision, 0, 6, _precision == 1 ? "0' Place'" : "0' Places'"))
        {
            var places = (int)MathF.Round(precision);
            if (places != _precision)
            {
                _precision = places;
                _configuration.EditorConfiguration.EditorValuesPrecision = _precision;
                _configuration.Save();
            }
        }
        Ui.Tooltip("Level of precision to display while editing values");
    }

    /// <summary> Puts the next item on the current line when it fits there, else at the start of the next line. </summary>
    private static void SameLineIfFits(float nextWidth)
    {
        Im.Line.Same();
        if (Im.ContentRegion.Available.X < nextWidth)
            Im.Line.New();
    }

    private static float CheckboxWidth(string label)
        => Im.Style.FrameHeight + Im.Style.ItemInnerSpacing.X + Im.Font.CalculateSize(label).X;

    private static float OverlayFilterComboWidth
        => 150 * ImGuiHelpers.GlobalScale;

    /// <summary>
    /// Picks which bones the on-screen overlay draws dots for: main bones, the selected bone, all bones or one area.
    /// </summary>
    private void DrawOverlayFilterCombo()
    {
        var editorConfig = _configuration.EditorConfiguration;
        var preview = editorConfig.OverlayBoneFilter switch
        {
            OverlayBoneFilterMode.Area => $"{editorConfig.OverlayBoneFamily}",
            OverlayBoneFilterMode.SelectedOnly => "Selected bone only",
            OverlayBoneFilterMode.All => "All bones",
            _ => "Main bones",
        };

        Im.Item.SetNextWidth(OverlayFilterComboWidth);
        using var combo = Im.Combo.Begin("On character"u8, preview);
        CtrlHelper.AddHoverText("Which bones get a clickable dot on the preview character.\nThe selected bone always keeps its dot.");
        if (!combo)
            return;

        var mode = editorConfig.OverlayBoneFilter;
        var family = editorConfig.OverlayBoneFamily;
        if (Im.Selectable("Main bones"u8, mode == OverlayBoneFilterMode.Main))
            mode = OverlayBoneFilterMode.Main;
        if (Im.Selectable("Selected bone only"u8, mode == OverlayBoneFilterMode.SelectedOnly))
            mode = OverlayBoneFilterMode.SelectedOnly;
        if (Im.Selectable("All bones"u8, mode == OverlayBoneFilterMode.All))
            mode = OverlayBoneFilterMode.All;

        //one entry per area the preview character actually has bones in
        if (_editorManager.IsEditorActive && _editorManager.EditorProfile != null && _editorManager.EditorProfile.Armatures.Count > 0)
        {
            var families = _editorManager.EditorProfile.Armatures[0].GetAllBones()
                .Select(x => BoneData.GetBoneFamily(x.BoneName))
                .Where(x => x != BoneData.BoneFamily.Root)
                .Distinct()
                .Order()
                .ToList();

            if (families.Count > 0)
                Im.Separator();

            foreach (var areaFamily in families)
            {
                if (Im.Selectable($"{areaFamily}", mode == OverlayBoneFilterMode.Area && family == areaFamily))
                {
                    mode = OverlayBoneFilterMode.Area;
                    family = areaFamily;
                }
            }
        }

        if (mode == editorConfig.OverlayBoneFilter && family == editorConfig.OverlayBoneFamily)
            return;

        editorConfig.OverlayBoneFilter = mode;
        editorConfig.OverlayBoneFamily = family;
        _configuration.Save();
    }
}
