using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Game.ClientState.Keys;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Point mode: a point picked on the preview character's mesh gets the gizmo, and every bone weighted at it follows by its share of
/// the point's weights, rotations and scales turning around the point.
/// </summary>
public sealed unsafe partial class BoneGizmoOverlay
{
    private bool _pickArmed;
    private bool _pickRefusedLoading;
    private bool _pointFailed;

    //point mode got as far as handling picks in the last drawn frame; the overlay takes the mouse for picking only then, so a frame
    //that returns early (no character, no camera) can't leave a full-screen window holding the mouse with no way to cancel
    private bool _pointModeDrawn;

    private PointShares? _pointShares;
    private static readonly IReadOnlyDictionary<string, float> NoFactors = new Dictionary<string, float>();
    private IReadOnlyDictionary<string, float> _pointFactors = NoFactors;
    private int _pointSharesVersion;
    private float _pointSharesMinimumWeight = float.NaN;
    private HashSet<string> _pointLeftOut = new(StringComparer.Ordinal);
    private HashSet<string> _pointLeftOutScratch = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModelBone> _pointBones = new(StringComparer.Ordinal);
    private Func<string, bool>? _isLeftOutOfPoint;
    private string? _mainRootName;

    private PointDragState? _pointDrag;

    /// <summary> The next click on the character picks a point, armed with the toolbar's Pick button. </summary>
    internal bool IsPickArmed
        => _pickArmed;

    /// <summary> The bones that follow the picked point with their shares, null without a pick. </summary>
    internal PointShares? PointShares
        => _pointShares;

    /// <summary> The last pick was refused because the character's models were still loading. </summary>
    internal bool PickRefusedLoading
        => _pickRefusedLoading;

    /// <summary> Point mode hit an error and is off until it is switched off and on again. </summary>
    internal bool PointModeFailed
        => _pointFailed;

    internal void SetPickArmed(bool armed)
        => _pickArmed = armed && !_pointFailed;

    /// <summary> Point mode wants the mouse: the Pick button is armed or Shift is held. </summary>
    private bool WantsPickInput()
        => _configuration.EditorConfiguration.PointEditing && !_pointFailed && (_pickArmed || Im.Io.KeyShift);

    /// <summary> Whether the overlay takes the mouse for picking this frame; called once per frame from <see cref="DrawConditions"/>. </summary>
    private bool TakesPickInput()
    {
        var drawn = _pointModeDrawn;
        _pointModeDrawn = false;
        return drawn && WantsPickInput();
    }

    /// <summary> Forgets the pick's shares and the arming; the renderer's pick goes with its <see cref="BoneInfluenceRenderer.Clear"/>. </summary>
    private void ResetPointMode()
    {
        _pickArmed = false;
        _pointModeDrawn = false;
        _pickRefusedLoading = false;
        _pointShares = null;
        _pointFactors = NoFactors;
        _pointSharesMinimumWeight = float.NaN;
        _pointLeftOut.Clear();
    }

    /// <summary> Point mode is off: no drag, no pick, and a failure is forgotten. </summary>
    private void LeavePointMode()
    {
        EndPointDrag(true);
        if (_influenceRenderer.HasPick)
            _influenceRenderer.ClearPick();

        ResetPointMode();
        _pointFailed = false;
    }

    /// <summary> A failure in point mode turns it off until it is switched off and on again, instead of throwing every frame. </summary>
    private void FailPointMode(Exception ex)
    {
        _pointFailed = true;
        EndPointDrag(true);
        _gizmoHovered = false;
        //the failure may have come halfway through the model upkeep the glow shares
        _influenceRenderer.Clear();
        ResetPointMode();
        _logger.Error($"Point mode failed and is off until it is switched off and on again: {ex}");
    }

    private void DrawPointMode(Armature armature, CharacterBase* cBase, ushort objectIndex, in Matrix4x4 modelView, in Matrix4x4 projection,
        float near, float far, in Matrix4x4 toClip, Vector2 origin, Vector2 size)
    {
        if (_pointFailed)
        {
            DrawInfluence(armature, cBase, objectIndex, modelView, toClip, origin, size);
            return;
        }

        _pointModeDrawn = true;
        bool picked;
        try
        {
            _influenceRenderer.UpdatePoint(cBase, objectIndex);
            CollectPointBones(armature);
            if (!_influenceRenderer.HasPick)
            {
                EndPointDrag(true);
                _pointShares = null;
                _pointFactors = NoFactors;
            }
            else if (_pointDrag == null)
            {
                RefitPoint(false);
            }

            picked = HandlePick(cBase, objectIndex, modelView, projection, origin, size);
        }
        catch (Exception ex)
        {
            FailPointMode(ex);
            DrawInfluence(armature, cBase, objectIndex, modelView, toClip, origin, size);
            return;
        }

        if (_pointShares != null)
            DrawPointInfluence(cBase, objectIndex, modelView, toClip, origin, size);
        else
            DrawInfluence(armature, cBase, objectIndex, modelView, toClip, origin, size);

        var hasPosition = _influenceRenderer.TryGetPickPosition(out var pickPosition);

        //the click lands where the new point's gizmo goes, skip the gizmo this frame so it can't start a drag
        if (picked)
        {
            _gizmoHovered = false;
            return;
        }

        DrawPointGizmo(cBase, hasPosition, pickPosition, modelView, GizmoMath.GizmoProjection(projection, near, far), projection.M44 != 0,
            origin, size);
    }

    /// <summary> The point glow with the overlay's failure handling of <see cref="DrawInfluence"/>. </summary>
    private void DrawPointInfluence(CharacterBase* cBase, ushort objectIndex, in Matrix4x4 toView, in Matrix4x4 toClip, Vector2 origin,
        Vector2 size)
    {
        if (!_configuration.EditorConfiguration.HighlightBoneInfluence)
            _influenceFailed = false;

        if (_influenceFailed)
            return;

        try
        {
            _influenceRenderer.DrawPointGlow(cBase, objectIndex, _pointFactors, _pointSharesVersion, toView, toClip, origin, size);
        }
        catch (Exception ex)
        {
            _influenceFailed = true;
            _influenceRenderer.Clear();
            _logger.Error($"Bone influence glow failed and is off until Highlight Influence is switched off and on again: {ex}");
        }
    }

    /// <summary> The first bone of each name, and the main root bone, which never follows a point. </summary>
    private void CollectPointBones(Armature armature)
    {
        _pointBones.Clear();
        foreach (var bone in armature.GetAllBones())
            _pointBones.TryAdd(bone.BoneName, bone);

        _mainRootName = armature.PartialSkeletonCount > 0 && armature.GetBoneCountOfPartial(0) > 0 ? armature[0, 0].BoneName : null;
    }

    /// <summary>
    /// Bones that never get a share: the main root bone, root bones unless root editing is on (the overlay's rule), bones with
    /// propagation on (they would drag their descendants, which may have shares of their own) and bones the armature doesn't have.
    /// </summary>
    private bool IsLeftOutOfPoint(string boneName)
        => !_pointBones.ContainsKey(boneName)
            || boneName == _mainRootName
            || (!_configuration.EditorConfiguration.RootPositionEditingEnabled && BoneData.GetBoneFamily(boneName) == BoneData.BoneFamily.Root)
            || Propagates(boneName);

    private bool Propagates(string boneName)
        => _editorManager.CurrentlyEditedTemplate?.Bones.TryGetValue(boneName, out var transform) == true
            && (transform.PropagateTranslation || transform.PropagateRotation || transform.PropagateScale);

    /// <summary> Works the shares out again when the minimum weight or the bones left out changed, from the weights at pick time. </summary>
    private void RefitPoint(bool force)
    {
        var minimumWeight = Math.Clamp(_configuration.EditorConfiguration.PointMinimumWeight, PointEditMath.MinMinimumWeight,
            PointEditMath.MaxMinimumWeight);
        _pointLeftOutScratch.Clear();
        foreach (var name in _influenceRenderer.PickBoneNames)
        {
            if (IsLeftOutOfPoint(name))
                _pointLeftOutScratch.Add(name);
        }

        if (!force && _pointShares != null && minimumWeight == _pointSharesMinimumWeight && _pointLeftOut.SetEquals(_pointLeftOutScratch))
            return;

        (_pointLeftOut, _pointLeftOutScratch) = (_pointLeftOutScratch, _pointLeftOut);
        _isLeftOutOfPoint ??= name => _pointLeftOut.Contains(name);
        _pointShares = _influenceRenderer.SharePick(minimumWeight, _isLeftOutOfPoint);
        _pointFactors = _pointShares?.Bones.ToDictionary(b => b.Bone, b => b.Factor, StringComparer.Ordinal) ?? NoFactors;
        _pointSharesMinimumWeight = minimumWeight;
        ++_pointSharesVersion;
    }

    /// <summary>
    /// Picks a point with a left click while the Pick button is armed or Shift is held, and the mouse is on the character rather than
    /// on another window, item, popup or the gizmo. Escape or a right click disarms the button. True when a click was taken.
    /// </summary>
    private bool HandlePick(CharacterBase* cBase, ushort objectIndex, in Matrix4x4 modelView, in Matrix4x4 projection, Vector2 origin, Vector2 size)
    {
        if (_pickArmed)
        {
            //Dalamud hands Escape to ImGui only while ImGui asks for text input; registering it asks for that while the button is
            //armed and keeps the Escape that cancels from also opening the game's system menu. Shift is held for one click only
            _keyboard.RegisterKey(VirtualKey.ESCAPE);
            if (Im.Keyboard.IsPressed(Key.Escape, false) || Im.Mouse.IsClicked(MouseButton.Right))
                _pickArmed = false;
        }

        if (!WantsPickInput()
            || _pointDrag != null
            || _gizmoHovered
            || Im.Item.AnyActive
            || Im.Popup.IsOpen("##AnyPopup"u8, PopupQueryFlags.AnyPopup)
            //while picking the overlay takes inputs and is hovered itself, any other hovered window is in front of it
            || (Im.Window.Hovered(HoveredFlags.AnyWindow) && !Im.Window.Hovered())
            || (Im.Mouse.AnyButtonDown && !Im.Mouse.IsClicked(MouseButton.Left)))
            return false;

        Im.Mouse.WantCaptureNextFrame(true);
        if (!Im.Mouse.IsClicked(MouseButton.Left))
            return false;

        if (!PointEditMath.TryScreenRay(Im.Mouse.Position, origin, size, modelView, projection, out var rayOrigin, out var rayDirection))
            return false;

        var result = _influenceRenderer.PickPoint(cBase, objectIndex, rayOrigin, rayDirection);
        _pickRefusedLoading = result == PointPickResult.Loading;
        if (result != PointPickResult.Hit)
            return false;

        _pickArmed = false;
        RefitPoint(true);
        return true;
    }

    private void DrawPointGizmo(CharacterBase* cBase, bool hasPosition, Vector3 pickPosition, Matrix4x4 view, Matrix4x4 projection,
        bool orthographic, Vector2 origin, Vector2 size)
    {
        if (_pointDrag == null && (!hasPosition || _pointShares is not { Bones.Length: > 0 }))
        {
            _gizmoHovered = false;
            return;
        }

        var mode = _pointDrag?.Mode ?? _configuration.EditorConfiguration.EditorMode switch
        {
            BoneAttribute.Rotation => PointEditMode.Rotate,
            BoneAttribute.Scale => PointEditMode.Scale,
            _ => PointEditMode.Move,
        };
        var operation = mode switch
        {
            PointEditMode.Rotate => ImGuizmoOperation.Rotate,
            PointEditMode.Scale => ImGuizmoOperation.Scale,
            _ => ImGuizmoOperation.Translate,
        };

        //the game shows an edit a frame later, so never re-read the point mid-drag
        var input = _pointDrag?.Current ?? Matrix4x4.CreateTranslation(pickPosition);
        var matrix = input;

        bool isUsing;
        ImGuizmo.SetID(GizmoId);
        try
        {
            ImGuizmo.BeginFrame();
            ImGuizmo.SetDrawlist();
            ImGuizmo.SetRect(origin.X, origin.Y, size.X, size.Y);
            ImGuizmo.SetOrthographic(orthographic);
            ImGuizmo.Enable(true);
            ImGuizmo.Manipulate(ref view, ref projection, operation, ImGuizmoMode.Local, ref matrix);
            isUsing = ImGuizmo.IsUsing();
            _gizmoHovered = ImGuizmo.IsOver();
        }
        finally
        {
            ImGuizmo.SetID(-1);
        }

        if (isUsing && _pointDrag == null)
            StartPointDrag(cBase, mode, input);

        if (_pointDrag != null)
        {
            if (!isUsing)
            {
                EndPointDrag(false);
            }
            else
            {
                //keep feeding ImGuizmo its own matrix, but don't re-apply (and fire template events) while the mouse is still
                var moved = matrix != _pointDrag.Current;
                _pointDrag.Current = matrix;
                if (moved || !_pointDrag.Applied)
                    ApplyPointDrag(_pointDrag);
            }
        }

        if (_gizmoHovered || isUsing)
            Im.Mouse.WantCaptureNextFrame(true);
    }

    /// <summary>
    /// Captures every following bone's pose and edit at drag start, and who writes which mirrored edit. Bones that propagate by now
    /// or have no pose are skipped. One undo step for the whole drag.
    /// </summary>
    private void StartPointDrag(CharacterBase* cBase, PointEditMode mode, Matrix4x4 start)
    {
        var editor = _configuration.EditorConfiguration;
        var partialCount = cBase->Skeleton->PartialSkeletonCount;
        var template = _editorManager.CurrentlyEditedTemplate;
        var candidates = new List<(string Bone, float Factor, string? Twin)>();
        var starts = new Dictionary<string, (float Factor, Vector3 Position, Quaternion Rotation, BoneTransform Edit)>(StringComparer.Ordinal);
        foreach (var (name, factor) in _pointShares?.Bones ?? [])
        {
            if (Propagates(name) || !_pointBones.TryGetValue(name, out var bone) || bone.PartialSkeletonIndex >= partialCount)
                continue;

            var transform = bone.GetGameTransform(cBase, ModelBone.PoseType.Model);
            if (transform.Equals(Constants.NullTransform))
                continue;

            var edit = template?.Bones.TryGetValue(name, out var existing) == true ? new BoneTransform(existing) : new BoneTransform();
            candidates.Add((name, factor, MirrorTwinName(bone)));
            starts[name] = (factor, transform.Translation.ToVector3(), transform.Rotation.ToQuaternion(), edit);
        }

        //a twin left out (propagation on, root) keeps its own transform, the bone then writes only itself
        var plan = PointEditMath.MirrorPlan(candidates, editor.BoneMirroringEnabled && editor.ShowLiveBones, twin => !IsLeftOutOfPoint(twin));
        var bones = plan.Select(p =>
        {
            var (factor, position, rotation, edit) = starts[p.Bone];
            var mirrorToTwin = p.Twin != null ? _pointBones[p.Bone].MirrorToTwin : null;
            return new PointDragBone(p.Bone, p.Twin, mirrorToTwin, factor, position, rotation, edit);
        }).ToArray();

        _pointDrag = new PointDragState(mode, start, bones) { Current = start };
        _editorManager.BeginEdit();
    }

    private void ApplyPointDrag(PointDragState drag)
    {
        //edits are computed from the values captured at drag start, never accumulated frame to frame
        var change = PointEditMath.Change(drag.Mode, drag.Start, drag.Current, ref drag.Turn);

        //a click without moving must not touch the template; once something was applied, dragging back restores the start values
        if (!change.Moved && !drag.Applied)
            return;

        var point = drag.Start.Translation;
        foreach (var bone in drag.Bones)
        {
            var startEdit = new PointBoneEdit(bone.StartEdit.Translation, bone.StartEdit.Rotation, bone.StartEdit.Scaling);
            var edit = PointEditMath.EditBone(drag.Mode, change, bone.Factor, point, bone.StartPosition, bone.StartRotation, startEdit);
            var transform = new BoneTransform(bone.StartEdit)
            {
                Translation = edit.Translation,
                Rotation = edit.Rotation,
                Scaling = edit.Scaling,
            };
            _editorManager.ModifyBoneTransformMirrored(bone.Name, transform, bone.TwinName, linkScale: false, mirrorToTwin: bone.MirrorToTwin);
        }

        drag.Applied = true;
    }

    /// <summary> Ends a point drag in progress, see <see cref="EndDrag"/>. </summary>
    private void EndPointDrag(bool resetGizmo)
    {
        if (_pointDrag == null)
            return;

        _pointDrag = null;
        _editorManager.EndEdit();

        if (resetGizmo)
            ResetGizmo();
    }

    /// <param name="MirrorToTwin"> The bone's <see cref="ModelBone.MirrorToTwin"/> when it writes a twin. </param>
    /// <param name="StartPosition"> The joint at drag start, edit included. </param>
    /// <param name="StartRotation"> The model rotation at drag start, edit included. </param>
    private sealed record PointDragBone(string Name, string? TwinName, Matrix4x4? MirrorToTwin, float Factor, Vector3 StartPosition,
        Quaternion StartRotation, BoneTransform StartEdit);

    /// <param name="start"> The gizmo at drag start: the picked point, no rotation, unit scale. </param>
    private sealed class PointDragState(PointEditMode mode, Matrix4x4 start, PointDragBone[] bones)
    {
        public PointEditMode Mode { get; } = mode;
        public Matrix4x4 Start { get; } = start;
        public PointDragBone[] Bones { get; } = bones;
        public Matrix4x4 Current { get; set; }
        public bool Applied { get; set; }

        /// <summary> A rotate drag's turn, followed frame to frame so it can pass 180° and 360°. </summary>
        public PointTurnTracker Turn;
    }
}
