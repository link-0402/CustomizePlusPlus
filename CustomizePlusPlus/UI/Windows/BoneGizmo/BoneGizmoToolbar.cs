using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Small on-screen bar with the Move / Rotate / Scale switches of the bone gizmo and its point mode, shown together with the overlay.
/// </summary>
public sealed class BoneGizmoToolbar : Luna.OverlayWindow
{
    private readonly BoneGizmoOverlay _overlay;
    private readonly PluginConfiguration _configuration;
    private readonly EditorBoneFocus _boneFocus;
    private readonly EditorUndoHotkeys _undoHotkeys;

    public BoneGizmoToolbar(BoneGizmoOverlay overlay, PluginConfiguration configuration, EditorBoneFocus boneFocus, EditorUndoHotkeys undoHotkeys)
        : base("##CPlusBoneGizmoModes",
            WindowFlags.NoTitleBar | WindowFlags.AlwaysAutoResize | WindowFlags.NoScrollbar | WindowFlags.NoCollapse |
            WindowFlags.NoFocusOnAppearing | WindowFlags.NoNav)
    {
        _overlay = overlay;
        _configuration = configuration;
        _boneFocus = boneFocus;
        _undoHotkeys = undoHotkeys;

        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
        => _overlay.IsEditorReady;

    public override void PreDraw()
    {
        var viewport = Im.Viewport.Main;
        Im.Window.SetNextPosition(
            new Vector2(viewport.Center.X, viewport.Position.Y + 40 * ImGuiHelpers.GlobalScale),
            Condition.FirstUseEver,
            new Vector2(0.5f, 0));
    }

    public override void Draw()
    {
        _undoHotkeys.Handle();

        DrawModeButton(BoneAttribute.Position, FontAwesomeIcon.ArrowsUpDownLeftRight, "Move");
        Im.Line.Same();
        DrawModeButton(BoneAttribute.Rotation, FontAwesomeIcon.ArrowsSpin, "Rotate");
        Im.Line.Same();
        DrawModeButton(BoneAttribute.Scale, FontAwesomeIcon.ExpandAlt, "Scale");

        Im.Line.Same();
        DrawPointModeButton();

        if (_configuration.EditorConfiguration.PointEditing)
        {
            Im.Line.Same();
            DrawPickButton();
            Im.Line.Same();
            DrawMinimumWeightSlider();
            Im.Line.Same();
            Im.Cursor.FrameAlign();
            DrawPointStatus();
            return;
        }

        Im.Line.Same();
        Im.Cursor.FrameAlign();
        var selected = _boneFocus.SelectedBoneName;
        if (selected != null && _boneFocus.SelectedCount > 1)
            Im.Text($"{BoneData.GetBoneDisplayName(selected)} (+{_boneFocus.SelectedCount - 1})");
        else if (selected != null)
            Im.Text(BoneData.GetBoneDisplayName(selected));
        else
            Im.Text("Click a bone"u8, Im.Color.Get(ImGuiColor.TextDisabled));
    }

    private void DrawPointModeButton()
    {
        var editor = _configuration.EditorConfiguration;
        using var color = ImGuiColor.Text.Push(Constants.Colors.Active, editor.PointEditing);
        if (ImEx.Icon.Button(FontAwesomeIcon.Bullseye.Icon(),
                "Point mode: pick a point on the character and move, rotate or scale the mesh around it.\nEvery bone weighted there follows by its share."u8))
        {
            editor.PointEditing = !editor.PointEditing;
            _configuration.Save();
        }
    }

    private void DrawPickButton()
    {
        var armed = _overlay.IsPickArmed;
        using var color = ImGuiColor.Text.Push(Constants.Colors.Active, armed);
        if (ImEx.Icon.Button(FontAwesomeIcon.Crosshairs.Icon(),
                "Pick a point: the next click on the character picks it. Holding Shift and clicking picks too.\nEscape or a right click cancels."u8))
            _overlay.SetPickArmed(!armed);
    }

    private void DrawMinimumWeightSlider()
    {
        var editor = _configuration.EditorConfiguration;
        var percent = Math.Clamp(editor.PointMinimumWeight, PointEditMath.MinMinimumWeight, PointEditMath.MaxMinimumWeight) * 100;
        Im.Item.SetNextWidth(110 * ImGuiHelpers.GlobalScale);
        if (Im.Slider("##PointMinimumWeight"u8, ref percent, "min %.0f%%"u8, PointEditMath.MinMinimumWeight * 100, PointEditMath.MaxMinimumWeight * 100,
                SliderFlags.AlwaysClamp))
        {
            editor.PointMinimumWeight = Math.Clamp(percent / 100, PointEditMath.MinMinimumWeight, PointEditMath.MaxMinimumWeight);
            _configuration.Save();
        }

        Im.Tooltip.OnHover(
            "Minimum weight: bones weighted at the picked point at least this much follow it, the most weighted fully and the rest by their weight relative to it."u8);
    }

    private void DrawPointStatus()
    {
        var disabled = Im.Color.Get(ImGuiColor.TextDisabled);
        if (_overlay.PointModeFailed)
        {
            Im.Text("Point mode failed, see the log; switch it off and on to retry"u8, disabled);
            return;
        }

        if (_overlay.PointShares is not { } shares)
        {
            if (_overlay.PickRefusedLoading)
                Im.Text("The character's models are still loading, pick again in a moment"u8, disabled);
            else
                Im.Text("Pick a point, or Shift+click"u8, disabled);
            return;
        }

        var count = shares.Bones.Length;
        Im.Text($"{count} {(count == 1 ? "bone" : "bones")}, point follows {MathF.Round(shares.Follow * 100)}%");
        if (!Im.Item.Hovered())
            return;

        using var tooltip = Im.Tooltip.Begin();
        foreach (var (bone, factor) in shares.Bones)
            Im.Text($"{BoneData.GetBoneDisplayName(bone)}  {MathF.Round(factor * 100)}%");

        if (shares.LeftOut.Length == 0)
            return;

        Im.Text("Left out:"u8, disabled);
        foreach (var bone in shares.LeftOut)
            Im.Text(BoneData.GetBoneDisplayName(bone), disabled);
    }

    private void DrawModeButton(BoneAttribute mode, FontAwesomeIcon icon, string tooltip)
    {
        using var id = Im.Id.Push(tooltip);
        using var color = ImGuiColor.Text.Push(Constants.Colors.Active, _configuration.EditorConfiguration.EditorMode == mode);
        if (ImEx.Icon.Button(icon.Icon(), tooltip))
        {
            _configuration.EditorConfiguration.EditorMode = mode;
            _configuration.Save();
        }
    }
}
