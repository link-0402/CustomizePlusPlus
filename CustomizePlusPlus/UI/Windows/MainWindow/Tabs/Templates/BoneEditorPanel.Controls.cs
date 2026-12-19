using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using CustomizePlusPlus.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private bool ResetBoneButton(BoneEditRow bone, BoneAttribute attribute)
    {
        var output = DrawIconButton(
            "Reset",
            FontAwesomeIcon.Recycle,
            $"Reset {SelectionLabel(bone)} to default {attribute} values");

        if (output)
        {
            //every selected bone and the twins their edits mirror to
            var bones = SelectionWithTwins();
            _editorManager.ExecuteAtomicEdit(() =>
            {
                foreach (var name in bones)
                    _editorManager.ResetBoneAttributeChanges(name, attribute);
            });
            _editStarts = null;
        }

        return output;
    }

    /// <summary>
    /// Resets the position, rotation and scale of every selected bone (and their twins, in mirror mode) to default in one undo step.
    /// </summary>
    private void ResetSelectedBoneButton(BoneEditRow bone, string? twin)
    {
        var tooltip = twin == null || _boneFocus.SelectedCount > 1
            ? $"Reset {SelectionLabel(bone)} to default position, rotation and scale"
            : $"Reset '{bone.BoneDisplayName}' and '{BoneData.GetBoneDisplayName(twin)}' to default position, rotation and scale";
        if (!DrawIconButton("ResetSelected", FontAwesomeIcon.Recycle, tooltip, !_isUnlocked))
            return;

        var bones = SelectionWithTwins();
        _editorManager.ExecuteAtomicEdit(() =>
        {
            foreach (var attribute in InspectorAttributes)
            {
                foreach (var name in bones)
                    _editorManager.ResetBoneAttributeChanges(name, attribute);
            }
        });
        _editStarts = null;
    }

    private bool RevertBoneButton(BoneEditRow bone, BoneAttribute attribute)
    {
        var output = DrawIconButton(
            "Revert",
            FontAwesomeIcon.ArrowCircleLeft,
            $"Revert {SelectionLabel(bone)} to last saved {attribute} values");

        if (output)
        {
            //every selected bone and the twins their edits mirror to
            var bones = SelectionWithTwins();
            _editorManager.ExecuteAtomicEdit(() =>
            {
                foreach (var name in bones)
                    _editorManager.RevertBoneAttributeChanges(name, attribute);
            });
            _editStarts = null;
        }

        return output;
    }

    private bool PropagateCheckbox(BoneEditRow bone, ref bool enabled)
    {
        const FontAwesomeIcon icon = FontAwesomeIcon.Link;
        var id = $"##Propagate{bone.BoneCodeName}";

        using var color = ImGuiColor.Text.Push(Constants.Colors.Active, enabled);
        var output = DrawIconButton(
            id,
            icon,
            $"Apply '{BoneData.GetBoneDisplayName(bone.BoneCodeName)}' transformations to its child bones");

        if (output)
            enabled = !enabled;

        return output;
    }

    private bool FavoriteButton(string codename)
    {
        var isFavorite = _favoriteBones.Contains(codename);

        const FontAwesomeIcon icon = FontAwesomeIcon.Star;
        var id = $"##Favorite{codename}";

        using var color = ImGuiColor.Text.Push(Constants.Colors.Favorite, isFavorite);
        var output = DrawIconButton(
            id,
            icon,
            $"Toggle favorite on '{BoneData.GetBoneDisplayName(codename)}' bone");

        if (output)
        {
            if (isFavorite)
                _favoriteBones.Remove(codename);
            else
                _favoriteBones.Add(codename);

            _configuration.EditorConfiguration.FavoriteBones = _favoriteBones.ToHashSet();
            _configuration.Save();
        }

        return isFavorite;
    }

    private static bool DrawIconButton(string id, FontAwesomeIcon icon, string tooltip, bool disabled = false)
    {
        using var pushId = Im.Id.Push(id);
        return ImEx.Icon.Button(icon.Icon(), tooltip, disabled);
    }

    /// <summary>
    /// The header row above an attribute's values in the inspector: its name, in the active colour when the on-screen gizmo edits it,
    /// and the axis labels. Rotation's columns come from <paramref name="rotation"/>; its red, green and blue columns turn about the
    /// body's left-right, up-down and front-back axes.
    /// </summary>
    private void DrawAttributeHeaderRow(BoneAttribute attribute, RotationDisplay rotation)
    {
        //the headers' labels repeat per attribute
        using var id = Im.Id.Push($"{attribute}Header");
        Im.Table.NextRow(TableRowFlags.Headers);

        Im.Table.NextColumn();
        var gizmoMode = _editingAttribute == attribute;
        using (ImGuiColor.Text.Push(Constants.Colors.Active, gizmoMode))
            Im.Table.Header($"{attribute}");
        if (gizmoMode)
            CtrlHelper.AddHoverText("The on-screen gizmo edits this");

        if (attribute == BoneAttribute.Rotation)
        {
            DrawHeaderCell(rotation.ColumnName(0), AxisXHeaderColor, rotation.ColumnTooltip(0));
            DrawHeaderCell(rotation.ColumnName(1), AxisYHeaderColor, rotation.ColumnTooltip(1));
            DrawHeaderCell(rotation.ColumnName(2), AxisZHeaderColor, rotation.ColumnTooltip(2));
        }
        else
        {
            DrawHeaderCell("X", AxisXHeaderColor);
            DrawHeaderCell("Y", AxisYHeaderColor);
            DrawHeaderCell("Z", AxisZHeaderColor);
        }

        DrawHeaderCell(attribute == BoneAttribute.Scale ? "All" : string.Empty);
    }

    private static void DrawHeaderCell(string label, Vector4? color = null, string? tooltip = null)
    {
        Im.Table.NextColumn();
        if (color.HasValue)
            Im.Table.SetBackgroundColor(TableBackgroundTarget.Cell, color.Value);

        Im.Table.Header(label);
        if (tooltip != null)
            CtrlHelper.AddHoverText(tooltip);
    }

    private static void NextAxisCell(Vector4 color)
    {
        Im.Table.NextColumn();
        Im.Table.SetBackgroundColor(TableBackgroundTarget.Cell, color);
    }

    private static void SetEditedRowBackground(bool edited)
    {
        if (edited)
            Im.Table.SetBackgroundColor(TableBackgroundTarget.Row1, WithAlpha(ImGuiColor.CheckMark, 0.08f));
    }

    private static (bool X, bool Y, bool Z) GetEditedAxes(Vector3 value, BoneAttribute attribute)
        => (
            IsValueEdited(value.X, attribute),
            IsValueEdited(value.Y, attribute),
            IsValueEdited(value.Z, attribute)
        );

    private static bool IsValueEdited(float value, BoneAttribute attribute)
    {
        return attribute switch
        {
            BoneAttribute.Rotation => Math.Abs(value) > 0.1f,
            BoneAttribute.Scale or BoneAttribute.ChildScaling => Math.Abs(value - 1f) > 0.00001f,
            _ => Math.Abs(value) > 0.00001f
        };
    }

    private bool FullBoneSlider(string label, ref Vector3 value, BoneAttribute attribute)
    {
        var velocity = attribute == BoneAttribute.Rotation ? 0.1f : 0.001f;
        var minValue = attribute == BoneAttribute.Rotation ? -360.0f : -10.0f;
        var maxValue = attribute == BoneAttribute.Rotation ? 360.0f : 10.0f;

        var temp = attribute switch
        {
            BoneAttribute.Position => 0.0f,
            BoneAttribute.Rotation => 0.0f,
            _ => value.X == value.Y && value.Y == value.Z ? value.X : 1.0f
        };

        if (DragBoneValue(label, ref temp, minValue, maxValue, velocity))
        {
            value = new Vector3(temp, temp, temp);
            return true;

        }

        return false;
    }

    private bool TrackedFullBoneSlider(string label, ref Vector3 value, BoneAttribute attribute, out bool editEnded)
    {
        var changed = FullBoneSlider(label, ref value, attribute);
        editEnded = TrackEdit(changed);
        return changed;
    }

    /// <summary>
    /// Opens a pending undo step when the last widget activates and reports whether it closed the step. Only the widget that opened the
    /// step closes it: going straight from one widget to another can activate the new one before the old one deactivates in the same
    /// frame, and the old one must not end the new one's step.
    /// The step is opened by <see cref="OpenPendingEdit"/> after the last row, once every row's changes are applied: tabbing out of
    /// a typed value reports that value in the frame the next field activates, and it belongs to the old field's step. The next
    /// field can sit in an earlier row (Shift+Tab), so the end of its own row is too early.
    /// </summary>
    private bool TrackEdit(bool changed)
    {
        var widget = Im.Native.Methods.Internal.GetItemId();
        if (Im.Item.Activated)
        {
            _editWidget = widget;
            if (changed) //its own first change has to come after the step opens
                BeginInspectorEdit();
            else
                _editBeginPending = true;
        }

        if (!Im.Item.Deactivated || _editWidget != widget)
            return false;

        _editWidget = null;
        return true;
    }

    /// <summary> Opens the undo step of a widget activated this frame; call it after all rows have applied and ended their edits. </summary>
    private void OpenPendingEdit()
    {
        if (!_editBeginPending)
            return;

        _editBeginPending = false;
        BeginInspectorEdit();
    }

    /// <summary> Opens the undo step of an inspector edit; the selected bones' start values are taken at its first change. </summary>
    private void BeginInspectorEdit()
    {
        _editorManager.BeginEdit();
        _editStarts = null;
    }

    /// <summary> Closes the undo step of an inspector edit. </summary>
    private void EndInspectorEdit()
    {
        _editorManager.EndEdit();
        _editStarts = null;
    }

    /// <summary>
    /// The value <paramref name="bone"/> had when the inspector edit in progress first changed the selection, taken from the edited
    /// template (the default for a bone it doesn't have). Taken now when no edit is in progress or the selection changed since.
    /// </summary>
    private BoneTransform EditStartOf(string bone)
    {
        if (_editStarts == null || _editStartsVersion != _boneFocus.SelectionVersion)
        {
            _editStarts = new Dictionary<string, BoneTransform>(StringComparer.Ordinal);
            _editStartsVersion = _boneFocus.SelectionVersion;
        }

        if (!_editStarts.TryGetValue(bone, out var start))
        {
            start = _editorManager.CurrentlyEditedTemplate?.Bones.TryGetValue(bone, out var transform) == true && transform != null
                ? new BoneTransform(transform)
                : new BoneTransform();
            _editStarts[bone] = start;
        }

        return start;
    }

    /// <summary>
    /// Writes an edit of the primary bone <paramref name="primary"/> in <paramref name="attribute"/>, which was handed
    /// <paramref name="value"/> and now reads <paramref name="primaryNow"/>, to every selected bone: each takes the change the primary took
    /// since the edit began (<see cref="MultiBoneEdit.Apply"/>, as <paramref name="kind"/> says), each bone written once.
    /// </summary>
    private void ApplyToSelection(BoneEditRow primary, BoneAttribute attribute, BoneTransform primaryNow, Vector3 value,
        MultiBoneEdit.Kind kind = MultiBoneEdit.Kind.PerAxis)
    {
        var name = primary.BoneCodeName;
        //the inspector shows the primary bone, so this is only a guard
        if (_boneFocus.SelectedBoneName != name)
        {
            ApplyBoneTransform(primary, primaryNow);
            return;
        }

        var plan = PlanSelectionEdit();
        //every start value before the first write, so no bone's start is read after another bone's write reached it
        var primaryStart = EditStartOf(name);
        foreach (var target in plan)
            EditStartOf(target.Bone);

        foreach (var target in plan)
        {
            var transform = target.Bone == name
                ? primaryNow
                : MultiBoneEdit.Apply(attribute, primaryStart, primaryNow, value, EditStartOf(target.Bone), kind);
            _editorManager.ModifyBoneTransformMirrored(target.Bone, transform, target.Twin, target.LinkBone,
                _rows.TryGetValue(target.Bone, out var row) ? row.Basis?.MirrorToTwin : null, target.LinkTwin);
        }
    }

    /// <summary> The selected bones and the twins their edits mirror to, for a reset or a revert of all of them. </summary>
    private List<string> SelectionWithTwins()
    {
        var names = new List<string>();
        foreach (var target in PlanSelectionEdit())
        {
            names.Add(target.Bone);
            if (target.Twin != null)
                names.Add(target.Twin);
        }

        return MultiBoneEdit.ResetOrder(names);
    }

    /// <summary> "'Name'" for one selected bone, "'Name' and N more selected bones" for several, for the inspector's tooltips. </summary>
    private string SelectionLabel(BoneEditRow bone)
    {
        var others = _boneFocus.IsSelected(bone.BoneCodeName) ? _boneFocus.SelectedCount - 1 : 0;
        return others switch
        {
            0 => $"'{bone.BoneDisplayName}'",
            1 => $"'{bone.BoneDisplayName}' and 1 more selected bone",
            _ => $"'{bone.BoneDisplayName}' and {others} more selected bones",
        };
    }

    private bool SingleValueSlider(string label, ref float value, BoneAttribute attribute)
    {
        var velocity = attribute == BoneAttribute.Rotation ? 0.1f : 0.001f;
        var minValue = attribute == BoneAttribute.Rotation ? -360.0f : -10.0f;
        var maxValue = attribute == BoneAttribute.Rotation ? 360.0f : 10.0f;

        var temp = value;
        if (DragBoneValue(label, ref temp, minValue, maxValue, velocity))
        {
            value = temp;
            return true;
        }

        return false;
    }

    private bool TrackedSingleValueSlider(string label, ref float value, BoneAttribute attribute, out bool editEnded)
    {
        var changed = SingleValueSlider(label, ref value, attribute);
        editEnded = TrackEdit(changed);
        return changed;
    }

    private bool DragBoneValue(string label, ref float value, float minValue, float maxValue, float velocity)
    {
        using var colors = Im.Color.Push(ImGuiColor.FrameBackground, DarkenWithMinimumAlpha(ImGuiColor.FrameBackground, 0.52f, 0.78f))
            .Push(ImGuiColor.FrameBackgroundHovered, DarkenWithMinimumAlpha(ImGuiColor.FrameBackgroundHovered, 0.64f, 0.86f))
            .Push(ImGuiColor.FrameBackgroundActive, DarkenWithMinimumAlpha(ImGuiColor.FrameBackgroundActive, 0.76f, 0.94f))
            .Push(ImGuiColor.Border, WithMinimumAlpha(ImGuiColor.Border, 0.30f));
        using var style = Im.Style.Push(ImStyleSingle.FrameBorderThickness, ImGuiHelpers.GlobalScale);

        //a value that rounds to zero is shown as 0, not "-0.000"; it only changes when the widget changes it
        var shown = BoneTransform.ForDisplay(value, _precision);
        Im.Item.SetNextWidthFull();
        if (!Im.Drag(label, ref shown, $"%.{_precision}f", minValue, maxValue, velocity))
            return false;

        value = shown;
        return true;
    }

    private static Vector4 DarkenWithMinimumAlpha(ImGuiColor color, float brightness, float alpha)
    {
        var value = Im.Color.Get(color).ToVector();
        value.X *= brightness;
        value.Y *= brightness;
        value.Z *= brightness;
        value.W = MathF.Max(value.W, alpha);
        return value;
    }

    private static Vector4 WithMinimumAlpha(ImGuiColor color, float alpha)
    {
        var value = Im.Color.Get(color).ToVector();
        value.W = MathF.Max(value.W, alpha);
        return value;
    }

    private static Vector4 WithAlpha(ImGuiColor color, float alpha)
    {
        var value = Im.Color.Get(color).ToVector();
        value.W = alpha;
        return value;
    }
}
