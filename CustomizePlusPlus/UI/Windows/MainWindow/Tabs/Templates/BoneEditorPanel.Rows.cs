using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Dalamud.Interface;
using System.Globalization;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private static readonly BoneAttribute[] InspectorAttributes = [BoneAttribute.Position, BoneAttribute.Rotation, BoneAttribute.Scale];

    /// <summary>
    /// The selected bone's name and its Position, Rotation and Scale rows, or a hint when no bone is selected or the bone list doesn't
    /// have the selected one.
    /// </summary>
    private void DrawInspector()
    {
        var selected = _boneFocus.SelectedBoneName;
        if (selected == null)
        {
            DrawSelectHint();
            return;
        }

        if (!_rows.TryGetValue(selected, out var bone))
        {
            DrawSelectHint();
            Im.Text(BoneData.GetBoneDisplayName(selected));
            Im.Line.Same();
            Im.Text(selected, Im.Color.Get(ImGuiColor.TextDisabled));
            Im.TextWrapped(IsRootHidden(selected)
                ? "Root bones are hidden; switch root editing on in the settings to edit them."
                : MissingBonesHint("The preview character's skeleton doesn't have this bone."));
            return;
        }

        using (Im.Id.Push(selected))
        {
            if (DrawModdedBoneWarning(selected))
                Im.Line.Same();

            Im.Cursor.FrameAlign();
            Im.Text(bone.BoneDisplayName);
            Im.Line.Same();
            Im.Text(selected, Im.Color.Get(ImGuiColor.TextDisabled));
            if (BoneData.IsIVCSCompatibleBone(selected))
                CtrlHelper.AddHoverText("IVCS Compatible");
            Im.Line.Same();
            FavoriteButton(selected);
            Im.Line.Same();
            var twin = PrimaryTwin(selected);
            ResetSelectedBoneButton(bone, twin);

            if (_boneFocus.SelectedCount > 1)
            {
                Im.Text($"+{_boneFocus.SelectedCount - 1} more selected", Im.Color.Get(ImGuiColor.TextDisabled));
                CtrlHelper.AddHoverText("Edits go to every selected bone: the same move and turn, the same scale ratio.\n"
                    + "Ctrl+click a bone to add or remove it, Shift+click to pick it with the bones below it.");
            }
            if (twin != null)
                Im.Text($"Mirrors to {BoneData.GetBoneDisplayName(twin)}", Im.Color.Get(ImGuiColor.TextDisabled));
            if (LinkedBoneScale.FollowerOf(selected) is { } follower)
                Im.Text($"Scale also applies to {BoneData.GetBoneDisplayName(follower)}", Im.Color.Get(ImGuiColor.TextDisabled));
        }

        using (Im.Style.PushY(ImStyleDouble.ItemSpacing, 0))
            DrawInspectorValues(selected, bone);

        OpenPendingEdit();
        DrawBoneEditHistory(selected, bone.Basis?.RotationDisplay);
    }

    private void DrawInspectorValues(string selected, BoneEditRow bone)
    {
        //one table for every bone, so its column widths stay put when the selection changes
        using var table = Im.Table.Begin("##BoneInspectorValues"u8, 5,
            TableFlags.BordersOuterHorizontal | TableFlags.BordersVertical | TableFlags.SizingStretchSame);
        if (!table)
            return;

        table.SetupColumn("##Buttons"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthFixed, 3.5f * CtrlHelper.IconButtonWidth);
        table.SetupColumn("##X"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);
        table.SetupColumn("##Y"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);
        table.SetupColumn("##Z"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);
        table.SetupColumn("##All"u8, TableColumnFlags.NoReorder | TableColumnFlags.WidthStretch);

        using var boneId = Im.Id.Push(selected);
        var isRoot = BoneData.GetBoneFamily(selected) == BoneData.BoneFamily.Root;
        var rotation = bone.Basis?.RotationDisplay ?? RotationDisplay.Fallback;
        foreach (var attribute in InspectorAttributes)
        {
            //root bones can't be rotated, as in the old bone table
            if (attribute == BoneAttribute.Rotation && isRoot)
                continue;

            DrawAttributeHeaderRow(attribute, rotation);
            CompleteBoneEditor(attribute, bone, rotation);
        }
    }

    /// <summary>
    /// The selected bone's edits in this editing session, oldest first, each with a button that removes just that edit.
    /// Rotations show in <paramref name="rotation"/>'s columns, as in the inspector.
    /// </summary>
    private void DrawBoneEditHistory(string boneName, RotationDisplay? rotation)
    {
        var log = _editorManager.GetBoneEditLog(boneName);
        if (!Im.Tree.Header($"History ({log.Count})###BoneEditHistory"))
            return;

        if (log.Count == 0)
        {
            Im.Text("No edits to this bone in this session."u8, Im.Color.Get(ImGuiColor.TextDisabled));
            return;
        }

        int? removeIndex = null;
        for (var i = 0; i < log.Count; i++)
        {
            var entry = log[i];
            using var id = Im.Id.Push(i);
            if (DrawIconButton("Remove", FontAwesomeIcon.Times, "Remove this edit; later edits stay", !_isUnlocked))
                removeIndex = i;
            Im.Line.Same();
            Im.Text(entry.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture), Im.Color.Get(ImGuiColor.TextDisabled));
            Im.Line.Same();
            Im.TextWrapped(BoneEditLog.Summarize(entry, _precision, rotation));
        }

        //after the loop, the entries after a removed one shift up
        if (removeIndex is { } index)
            _editorManager.RemoveBoneEditEntry(boneName, index);
    }

    private static void DrawSelectHint()
    {
        using var color = ImGuiColor.Text.Push(Im.Color.Get(ImGuiColor.TextDisabled).ToVector());
        Im.TextWrapped("Click a dot on the map or on the character."u8);
    }

    private void CompleteBoneEditor(BoneAttribute attribute, BoneEditRow bone, RotationDisplay rotation)
    {
        var codename = bone.BoneCodeName;
        var transform = new BoneTransform(bone.Transform);
        var isRotation = attribute == BoneAttribute.Rotation;

        var newVector = attribute switch
        {
            BoneAttribute.Position => transform.Translation,
            //the columns show turns about the body's axes, written back to the stored euler angles on change
            BoneAttribute.Rotation => rotation.ToDisplay(transform.Rotation),
            _ => transform.Scaling
        };

        var propagationEnabled = attribute switch
        {
            BoneAttribute.Position => transform.PropagateTranslation,
            BoneAttribute.Rotation => transform.PropagateRotation,
            _ => transform.PropagateScale
        };

        bool valueChanged = false;
        bool allChanged = false;
        bool atomicEdit = false;
        bool editEnded = false;
        var (xEdited, yEdited, zEdited) = GetEditedAxes(newVector, attribute);
        var rowEdited = xEdited || yEdited || zEdited || propagationEnabled;

        using var id = Im.Id.Push($"{attribute}");
        Im.Table.NextRow();
        SetEditedRowBackground(rowEdited);
        Im.Table.NextColumn();
        _parentRowScreenPosY = Im.Cursor.ScreenPosition.Y;
        using (var disabled = Im.Disabled(!_isUnlocked))
        {
            ResetBoneButton(bone, attribute);
            Im.Line.Same();
            RevertBoneButton(bone, attribute);
            Im.Line.Same();

            _propagateButtonXPos = Im.Cursor.X;
            if (PropagateCheckbox(bone, ref propagationEnabled))
            {
                atomicEdit = true;
                valueChanged = true;
            }

            // X
            NextAxisCell(xEdited ? AxisXEditedCellColor : AxisXCellColor);
            float tempX = newVector.X;
            if (TrackedSingleValueSlider("##X", ref tempX, attribute, out var xEditEnded))
            {
                newVector.X = tempX;
                valueChanged = true;
            }
            editEnded |= xEditEnded;
            if (isRotation)
                CtrlHelper.AddHoverText(rotation.ValueTooltip(0, transform.Rotation, _precision));

            // Y
            NextAxisCell(yEdited ? AxisYEditedCellColor : AxisYCellColor);
            float tempY = newVector.Y;
            if (TrackedSingleValueSlider("##Y", ref tempY, attribute, out var yEditEnded))
            {
                newVector.Y = tempY;
                valueChanged = true;
            }
            editEnded |= yEditEnded;
            if (isRotation)
                CtrlHelper.AddHoverText(rotation.ValueTooltip(1, transform.Rotation, _precision));

            // Z
            NextAxisCell(zEdited ? AxisZEditedCellColor : AxisZCellColor);
            float tempZ = newVector.Z;
            if (TrackedSingleValueSlider("##Z", ref tempZ, attribute, out var zEditEnded))
            {
                newVector.Z = tempZ;
                valueChanged = true;
            }
            editEnded |= zEditEnded;
            if (isRotation)
                CtrlHelper.AddHoverText(rotation.ValueTooltip(2, transform.Rotation, _precision));

            if (attribute == BoneAttribute.Scale)
            {
                Im.Table.NextColumn();
                if (rowEdited)
                    Im.Table.SetBackgroundColor(TableBackgroundTarget.Cell, WithAlpha(ImGuiColor.CheckMark, 0.12f));

                Vector3 tempScale = newVector;
                if (TrackedFullBoneSlider("##All", ref tempScale, attribute, out var allEditEnded))
                {
                    newVector = tempScale;
                    valueChanged = true;
                    allChanged = true;
                }
                editEnded |= allEditEnded;
            }
        }

        if (valueChanged)
        {
            void ApplyChange()
            {
                //the change of every other selected bone is worked out from the value handed to the primary, before the setter wraps,
                //clamps or snaps it; the All field scales them by one ratio, as it scales the primary evenly
                var value = isRotation ? rotation.ToStored(newVector) : newVector;
                transform.UpdateAttribute(attribute, value, propagationEnabled);
                ApplyToSelection(bone, attribute, transform, value, allChanged ? MultiBoneEdit.Kind.Uniform : MultiBoneEdit.Kind.PerAxis);
            }

            if (atomicEdit) //if this isn't atomic edit (ex checkbox), then changes will be persisted by EndEdit later
            {
                _editorManager.ExecuteAtomicEdit(ApplyChange);
                _editStarts = null;
            }
            else
            {
                ApplyChange();
            }
        }

        if (editEnded)
            EndInspectorEdit();

        if (attribute == BoneAttribute.Scale && propagationEnabled)
        {
            RenderChildScalingRow(bone, transform);
        }
    }

    private void ApplyBoneTransform(BoneEditRow bone, BoneTransform transform)
    {
        _editorManager.ModifyBoneTransformMirrored(
            bone.BoneCodeName,
            transform,
            _isMirrorModeEnabled ? bone.Basis?.TwinBone?.BoneName : null,
            mirrorToTwin: bone.Basis?.MirrorToTwin);
    }

    private void RenderChildScalingRow(BoneEditRow bone, BoneTransform transform)
    {
        var codename = bone.BoneCodeName;

        bool isChildScaleIndependent = transform.ChildScalingIndependent;
        bool childScaleChanged = false;
        bool allChanged = false;
        bool atomicEdit = false;
        bool editEnded = false;
        var childScale = isChildScaleIndependent ? transform.ChildScaling : transform.Scaling;
        var (childXEdited, childYEdited, childZEdited) = GetEditedAxes(childScale, BoneAttribute.ChildScaling);
        var xEdited = isChildScaleIndependent && childXEdited;
        var yEdited = isChildScaleIndependent && childYEdited;
        var zEdited = isChildScaleIndependent && childZEdited;
        var rowEdited = xEdited || yEdited || zEdited;

        using var id = Im.Id.Push("ChildScale");

        Im.Table.NextRow();
        SetEditedRowBackground(rowEdited);
        Im.Table.NextColumn();

        Im.Cursor.X = _propagateButtonXPos;

        using (var disabled = Im.Disabled(!_isUnlocked))
        {
            var wasLinked = !isChildScaleIndependent;

            using (ImGuiColor.Text.Push(Constants.Colors.Active, wasLinked))
            {
                if (DrawIconButton("ChildLink", FontAwesomeIcon.Link, "Toggle independent child scaling."))
                {
                    atomicEdit = true;
                    isChildScaleIndependent = !isChildScaleIndependent;
                    if (isChildScaleIndependent)
                    {
                        childScale = transform.Scaling;
                    }
                    else
                    {
                        transform.ChildScaling = Vector3.One;
                    }
                    transform.ChildScalingIndependent = isChildScaleIndependent;
                    childScaleChanged = true;
                }
            }

            CtrlHelper.AddHoverText(
                $"Link '{BoneData.GetBoneDisplayName(codename)}' child bone scaling to parent scaling");
        }

        // Draws a bracket between the two rows.
        var drawList = Im.Window.DrawList;
        var bracketColor = ImGuiColor.TextDisabled.Get();
        var lineThickness = 2.0f;

        var rowHeight = Im.Style.FrameHeight;
        var bracketWidth = CtrlHelper.IconButtonWidth * 0.3f;

        var availWidth = Im.ContentRegion.Available.X;
        var cursorScreenPos = Im.Cursor.ScreenPosition;
        var rightEdgeX = cursorScreenPos.X + availWidth - bracketWidth;

        var parentRowCenterY = _parentRowScreenPosY + rowHeight * 0.5f;
        var childRowCenterY = cursorScreenPos.Y + rowHeight * 0.5f;
        var bracketCenterY = (parentRowCenterY + childRowCenterY) * 0.5f;

        var topY = parentRowCenterY;
        var bottomY = bracketCenterY;
        var heightThird = (topY - bottomY) / 3;
        var topRightM = new Vector2(rightEdgeX + bracketWidth - 1, topY);
        var topLeft = new Vector2(rightEdgeX, topY);
        var bottomLeft = new Vector2(rightEdgeX, bottomY);
        var bottomLeftM = new Vector2(rightEdgeX - 1, bottomY); // Just works
        var bottomRight = new Vector2(rightEdgeX + bracketWidth, bottomY);

        drawList.Shape.Line(topRightM, topLeft, bracketColor, lineThickness);   // Top
        if (!isChildScaleIndependent)
        {
            drawList.Shape.Line(topLeft, bottomLeft, bracketColor, lineThickness); // Middle
        }
        else
        {
            var gapStart = new Vector2(rightEdgeX, topY - heightThird);
            var gapEnd = new Vector2(rightEdgeX, topY - 2 * heightThird);
            drawList.Shape.Line(topLeft, gapStart, bracketColor, lineThickness);
            drawList.Shape.Line(gapEnd, bottomLeft, bracketColor, lineThickness);
        }
        drawList.Shape.Line(bottomLeftM, bottomRight, bracketColor, lineThickness); // Bottom

        using (var disabled = Im.Disabled(!_isUnlocked || !isChildScaleIndependent))
        {
            NextAxisCell(xEdited ? AxisXEditedCellColor : AxisXCellColor);
            float tempChildX = childScale.X;
            if (TrackedSingleValueSlider("##child-X", ref tempChildX, BoneAttribute.Scale, out var xEditEnded))
            {
                childScale.X = tempChildX;
                childScaleChanged = true;
            }
            editEnded |= xEditEnded;

            NextAxisCell(yEdited ? AxisYEditedCellColor : AxisYCellColor);
            float tempChildY = childScale.Y;
            if (TrackedSingleValueSlider("##child-Y", ref tempChildY, BoneAttribute.Scale, out var yEditEnded))
            {
                childScale.Y = tempChildY;
                childScaleChanged = true;
            }
            editEnded |= yEditEnded;

            NextAxisCell(zEdited ? AxisZEditedCellColor : AxisZCellColor);
            float tempChildZ = childScale.Z;
            if (TrackedSingleValueSlider("##child-Z", ref tempChildZ, BoneAttribute.Scale, out var zEditEnded))
            {
                childScale.Z = tempChildZ;
                childScaleChanged = true;
            }
            editEnded |= zEditEnded;

            Im.Table.NextColumn();
            if (rowEdited)
                Im.Table.SetBackgroundColor(TableBackgroundTarget.Cell, WithAlpha(ImGuiColor.CheckMark, 0.12f));

            if (TrackedFullBoneSlider("##child-All", ref childScale, BoneAttribute.Scale, out var allEditEnded))
            {
                childScaleChanged = true;
                allChanged = true;
            }
            editEnded |= allEditEnded;
        }

        if (childScaleChanged)
        {
            //to every selected bone that propagates its scale, as the scale row's edits go
            void ApplyChange()
            {
                transform.ChildScaling = childScale;
                ApplyToSelection(bone, BoneAttribute.ChildScaling, transform, childScale,
                    allChanged ? MultiBoneEdit.Kind.Uniform : MultiBoneEdit.Kind.PerAxis);
            }

            if (atomicEdit) //if this isn't atomic edit (ex checkbox), then changes will be persisted by EndEdit later
            {
                _editorManager.ExecuteAtomicEdit(ApplyChange);
                _editStarts = null;
            }
            else
            {
                ApplyChange();
            }
        }

        if (editEnded)
            EndInspectorEdit();
    }
}

/// <summary>
/// Simple structure for representing a bone the editor can edit.
/// Can be constructed with or without access to a live armature.
/// </summary>
internal readonly record struct BoneEditRow
{
    public string BoneCodeName { get; }
    public string BoneDisplayName => BoneData.GetBoneDisplayName(BoneCodeName);
    public BoneTransform Transform { get; }
    public ModelBone? Basis { get; }

    /// <param name="transform"> The edited template's transform of the bone, null if it doesn't have one. </param>
    public BoneEditRow(ModelBone modelBone, BoneTransform? transform)
    {
        BoneCodeName = modelBone.BoneName;
        Transform = transform ?? new BoneTransform();
        Basis = modelBone;
    }

    public BoneEditRow(string codeName, BoneTransform transform)
    {
        BoneCodeName = codeName;
        Transform = transform;
        Basis = null;
    }

    /// <summary> The rows of the live skeleton's bones, valued from the editor's working copy: the skeleton is read-only, Customize+ applies the edit. </summary>
    public static IEnumerable<BoneEditRow> FromSkeleton(IEnumerable<ModelBone> bones, IReadOnlyDictionary<string, BoneTransform> working)
        => bones.Select(x => new BoneEditRow(x, working.GetValueOrDefault(x.BoneName)));
}
