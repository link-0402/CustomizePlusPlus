using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Templates;
using Dalamud.Bindings.ImGuizmo;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using Penumbra.GameData.Interop;
using System.Runtime.InteropServices;

namespace CustomizePlusPlus.UI.Windows.BoneGizmo;

/// <summary>
/// Full screen overlay shown while the template editor is active: draws clickable bone dots on the preview character
/// and a gizmo on the selected bone which edits the template.
/// </summary>
public sealed unsafe partial class BoneGizmoOverlay : Luna.OverlayWindow
{
    //ImGuizmo's context is shared by every plugin, so use our own id
    private const int GizmoId = 0x43505047;

    private const WindowFlags BaseFlags = WindowFlags.NoDecoration | WindowFlags.NoBackground | WindowFlags.NoSavedSettings |
        WindowFlags.NoFocusOnAppearing | WindowFlags.NoBringToFrontOnFocus | WindowFlags.NoNav;

    private static readonly Vector4 DotFillColor = new(0, 0, 0, 0.55f);
    private static readonly Vector4 DotOutlineColor = new(1, 1, 1, 0.85f);
    private static readonly Vector4 LineColor = new(1, 1, 1, 0.35f);

    private readonly TemplateEditorManager _editorManager;
    private readonly PluginConfiguration _configuration;
    private readonly ActorObjectManager _objectManager;
    private readonly EditorBoneFocus _boneFocus;
    private readonly BoneInfluenceRenderer _influenceRenderer;
    private readonly EditorUndoHotkeys _undoHotkeys;
    private readonly KeyboardManager _keyboard;
    private readonly Logger _logger;

    private bool _influenceFailed;
    private bool _weightCentresFailed;
    private bool _wasEditorActive;

    private readonly List<FrameBone> _frameBones = new();
    private readonly Dictionary<string, int> _frameBoneIndices = new();
    private readonly Func<ModelBone, bool> _isFrameBone;
    private readonly HashSet<string> _armatureBoneNames = new(StringComparer.Ordinal);
    private readonly Func<string, bool> _hasArmatureBone;

    //every bone of the skeleton by name (the first of a name, as the dots take it), rebuilt with the dots
    private readonly Dictionary<string, ModelBone> _bonesByName = new(StringComparer.Ordinal);
    private readonly Func<string, string?> _parentName;
    private readonly Func<string, string?> _twinName;
    //the twins the selected bones' edits mirror to, always shown as the selected bones are
    private readonly HashSet<string> _selectedTwinNames = new(StringComparer.Ordinal);

    private DragState? _drag;
    private bool _gizmoHovered;
    private Im.StyleDisposable? _style;

    /// <summary>
    /// The editor can be edited through the overlay right now. Evaluated once per frame in <see cref="DrawConditions"/>.
    /// </summary>
    public bool IsEditorReady { get; private set; }

    public BoneGizmoOverlay(
        TemplateEditorManager editorManager,
        PluginConfiguration configuration,
        ActorObjectManager objectManager,
        EditorBoneFocus boneFocus,
        BoneInfluenceRenderer influenceRenderer,
        EditorUndoHotkeys undoHotkeys,
        KeyboardManager keyboard,
        Logger logger)
        : base("##CPlusBoneGizmoOverlay", BaseFlags | WindowFlags.NoInputs, true)
    {
        _editorManager = editorManager;
        _configuration = configuration;
        _objectManager = objectManager;
        _boneFocus = boneFocus;
        _influenceRenderer = influenceRenderer;
        _undoHotkeys = undoHotkeys;
        _keyboard = keyboard;
        _logger = logger;
        _isFrameBone = bone => _frameBoneIndices.ContainsKey(bone.BoneName);
        _hasArmatureBone = _armatureBoneNames.Contains;
        _parentName = name => _bonesByName.TryGetValue(name, out var bone) ? bone.ParentBone?.BoneName : null;
        _twinName = name => _bonesByName.TryGetValue(name, out var bone) ? MirrorTwinName(bone) : null;

        IsOpen = true;
        RespectCloseHotkey = false;
    }

    public override bool DrawConditions()
    {
        //only when the editor closes, so a bone picked on the map of a template that isn't being edited stays selected
        if (_wasEditorActive && !_editorManager.IsEditorActive)
            _boneFocus.Select(null);
        //a failure while placing the dots lasts until the editor is started again
        if (!_wasEditorActive && _editorManager.IsEditorActive)
            _weightCentresFailed = false;
        _wasEditorActive = _editorManager.IsEditorActive;

        IsEditorReady = _editorManager.IsEditorActive
            && !_editorManager.IsEditorPaused
            && _editorManager.IsCharacterFound
            && _editorManager.EditorProfile.Armatures.Count > 0
            && _editorManager.EditorProfile.Armatures[0].IsBuilt;

        if (!IsEditorReady)
        {
            EndDrag(true);
            EndPointDrag(true);
            _gizmoHovered = false;
            _influenceRenderer.Clear();
            ResetPointMode();
            return false;
        }

        if (!_configuration.EditorConfiguration.PointEditing)
            LeavePointMode();

        //only take mouse input while dragging or picking, the rest of the time clicks have to reach the game and other windows
        var picking = TakesPickInput();
        Flags = _drag != null || _pointDrag != null || picking ? BaseFlags : BaseFlags | WindowFlags.NoInputs;
        return true;
    }

    public override void PreDraw()
    {
        var viewport = Im.Viewport.Main;
        Im.Window.SetNextPosition(viewport.Position);
        Im.Window.SetNextSize(viewport.Size);
        _style = Im.Style.Push(ImStyleDouble.WindowPadding, Vector2.Zero)
            .Push(ImStyleSingle.WindowBorderThickness, 0);
    }

    public override void PostDraw()
    {
        _style?.Dispose();
        _style = null;
    }

    public override void Draw()
    {
        try
        {
            DrawOverlay();
        }
        catch
        {
            //never leave the full screen overlay taking mouse input after a failure mid-drag
            EndDrag(true);
            EndPointDrag(true);
            _pickArmed = false;
            _gizmoHovered = false;
            throw;
        }
    }

    /// <summary>
    /// Draws the bone influence glow; a failure there switches the glow off instead of taking the gizmo with it,
    /// until Highlight Influence is switched off and on again.
    /// </summary>
    private void DrawInfluence(Armature armature, CharacterBase* cBase, ushort objectIndex, in Matrix4x4 modelView, in Matrix4x4 toClip,
        Vector2 origin, Vector2 size)
    {
        if (!_configuration.EditorConfiguration.HighlightBoneInfluence)
            _influenceFailed = false;

        if (_influenceFailed)
            return;

        try
        {
            _influenceRenderer.Draw(armature, cBase, objectIndex, _boneFocus.HoveredBoneName ?? _boneFocus.SelectedBoneName, modelView, toClip,
                origin, size);
        }
        catch (Exception ex)
        {
            _influenceFailed = true;
            _influenceRenderer.Clear();
            _logger.Error($"Bone influence glow failed and is off until Highlight Influence is switched off and on again: {ex}");
        }
    }

    /// <summary>
    /// Moves each dot from its joint to the centre of the mesh weighted to the bone; dots without one stay on the joint. A failure
    /// leaves every dot on its joint until the editor is started again; the glow keeps going, its models are loaded again.
    /// </summary>
    private void PlaceDotsOnWeights(Armature armature, CharacterBase* cBase, ushort objectIndex, in Matrix4x4 toClip, Vector2 origin, Vector2 size)
    {
        if (_weightCentresFailed)
            return;

        var bones = CollectionsMarshal.AsSpan(_frameBones);
        try
        {
            _influenceRenderer.UpdateWeightCentres(armature, cBase, objectIndex, _frameBoneIndices.Keys);
            for (var i = 0; i < bones.Length; ++i)
            {
                ref var bone = ref bones[i];
                if (!_influenceRenderer.TryGetWeightCentre(bone.Bone.BoneName, out var centre))
                    continue;

                var onScreen = GizmoMath.Project(centre, toClip, origin, size, out var screen);
                bone = bone with { OnScreen = onScreen, Screen = screen };
            }
        }
        catch (Exception ex)
        {
            _weightCentresFailed = true;
            //the failure may have come halfway through the model upkeep the glow shares
            _influenceRenderer.Clear();
            for (var i = 0; i < bones.Length; ++i)
                bones[i] = bones[i] with { OnScreen = bones[i].JointOnScreen, Screen = bones[i].JointScreen };

            _logger.Error($"Placing the bone dots on their weights failed, they stay on the joints until the editor is started again: {ex}");
        }
    }

    private void DrawOverlay()
    {
        //keep the overlay behind every other window so the dots never cover them
        BringWindowToDisplayBack(Im.Native.Methods.Internal.GetCurrentWindow());

        //never undo in the middle of a drag: the drag would write its values back and lose its own undo step
        if (_drag == null && _pointDrag == null)
            _undoHotkeys.Handle();
        else
            _undoHotkeys.Block();

        var armature = _editorManager.EditorProfile.Armatures[0];
        var cBase = FindCharacterBase(armature, out var objectIndex);
        if (cBase == null || cBase->Skeleton == null || !TryGetCamera(out var view, out var projection, out var near, out var far))
        {
            EndDrag(true);
            EndPointDrag(true);
            //no pick can happen this frame, so an armed button must not keep the overlay holding the mouse
            _pickArmed = false;
            _gizmoHovered = false;
            return;
        }

        var skeleton = cBase->Skeleton;
        var world = GizmoMath.World(skeleton->Transform.Position, skeleton->Transform.Rotation, skeleton->Transform.Scale);
        //bone transforms are in model space, so the gizmo works in model space with the character's world transform folded into the view
        var modelView = world * view;
        var toClip = modelView * projection;

        var viewport = Im.Viewport.Main;
        var origin = viewport.Position;
        var size = viewport.Size;

        if (_configuration.EditorConfiguration.PointEditing)
        {
            //no bone dots, hover tooltip or bone gizmo in point mode
            EndDrag(true);
            DrawPointMode(armature, cBase, objectIndex, modelView, projection, near, far, toClip, origin, size);
            return;
        }

        CollectBones(armature, cBase, toClip, origin, size);
        PlaceDotsOnWeights(armature, cBase, objectIndex, toClip, origin, size);

        var scale = ImGuiHelpers.GlobalScale;
        var hovered = FindHoveredBone(10 * scale);
        if (hovered != null)
            _boneFocus.Hover(hovered);

        //drawn first so the dots stay on top
        DrawInfluence(armature, cBase, objectIndex, modelView, toClip, origin, size);
        DrawDots(hovered, 5 * scale);

        if (hovered != null)
        {
            Im.Mouse.WantCaptureNextFrame(true);
            //the overlay's zero window padding would otherwise apply to the tooltip too
            using (new Im.StyleDisposable().PushDefault(ImStyleDouble.WindowPadding))
            using (Im.Tooltip.Begin())
            {
                Im.Text(BoneData.GetBoneDisplayName(hovered));
                Im.Text(hovered, Im.Color.Get(ImGuiColor.TextDisabled));
            }

            if (Im.Mouse.IsClicked(MouseButton.Left))
            {
                //the click lands on the new bone's gizmo centre, skip the gizmo this frame so it can't start a drag
                //Ctrl adds or removes the bone, Shift picks it with the bones below it that have a dot on screen
                _boneFocus.Click(hovered, Im.Io.KeyControl, Im.Io.KeyShift, _frameBones.Where(b => b.OnScreen).Select(b => b.Bone.BoneName),
                    _parentName);
                _gizmoHovered = false;
                return;
            }
        }

        DrawGizmo(modelView, GizmoMath.GizmoProjection(projection, near, far), projection.M44 != 0, origin, size);
    }

    private CharacterBase* FindCharacterBase(Armature armature, out ushort objectIndex)
    {
        objectIndex = 0;
        if (!_objectManager.TryGetValue(armature.ActorIdentifier, out var data))
            return null;

        //in GPose the same identifier has two objects, the GPose copy comes last
        for (var i = data.Objects.Count - 1; i >= 0; --i)
        {
            var actor = data.Objects[i];
            if (actor.Valid && actor.IsRenderedByGame() && actor.Model.AsCharacterBase != null)
            {
                objectIndex = actor.Index.Index;
                return actor.Model.AsCharacterBase;
            }
        }

        return null;
    }

    private static bool TryGetCamera(out Matrix4x4 view, out Matrix4x4 projection, out float near, out float far)
    {
        view = default;
        projection = default;
        near = far = 0;

        var cameraManager = CameraManager.Instance();
        if (cameraManager == null)
            return false;

        var camera = cameraManager->GetActiveCamera();
        if (camera == null)
            return false;

        var renderCamera = camera->CameraBase.SceneCamera.RenderCamera;
        if (renderCamera == null)
            return false;

        view = camera->CameraBase.SceneCamera.ViewMatrix;
        view.M44 = 1; //the game stores something else there
        projection = renderCamera->ProjectionMatrix;
        near = renderCamera->NearPlane;
        far = renderCamera->FarPlane;
        return true;
    }

    /// <summary>
    /// Rebuilt every frame because skeleton rebuilds replace the model bones. Distinct by name like the template, without the root bone
    /// which can only be edited from the table, and only the bones the overlay filter shows.
    /// </summary>
    private void CollectBones(Armature armature, CharacterBase* cBase, in Matrix4x4 toClip, Vector2 origin, Vector2 size)
    {
        _frameBones.Clear();
        _frameBoneIndices.Clear();

        var partialCount = cBase->Skeleton->PartialSkeletonCount;
        var filter = _configuration.EditorConfiguration.OverlayBoneFilter;
        var areaFamily = _configuration.EditorConfiguration.OverlayBoneFamily;
        var rootEditing = _configuration.EditorConfiguration.RootPositionEditingEnabled;

        //Main hides an old face bone when the skeleton also has its Dawntrail counterpart
        _armatureBoneNames.Clear();
        _bonesByName.Clear();
        foreach (var bone in armature.GetAllBones())
        {
            _armatureBoneNames.Add(bone.BoneName);
            _bonesByName.TryAdd(bone.BoneName, bone);
        }

        //every selected bone and its twin keep their dot, so the gizmo never loses its bone
        _selectedTwinNames.Clear();
        foreach (var name in _boneFocus.SelectedBones)
        {
            if (_twinName(name) is { } twin)
                _selectedTwinNames.Add(twin);
        }

        foreach (var bone in armature.GetAllBones())
        {
            //the main root bone is the first bone of partial 0
            if ((bone.PartialSkeletonIndex == 0 && bone.BoneIndex == 0) || _frameBoneIndices.ContainsKey(bone.BoneName))
                continue;

            if (bone.PartialSkeletonIndex >= partialCount)
                continue;

            var family = filter == OverlayBoneFilterMode.Area || !rootEditing ? BoneData.GetBoneFamily(bone.BoneName) : BoneData.BoneFamily.Unknown;

            //root bones only when the settings allow editing them, as on the bone map; before Shows, so a selected root bone stays hidden too
            if (!rootEditing && family == BoneData.BoneFamily.Root)
                continue;

            if (!_boneFocus.IsSelected(bone.BoneName) && !_selectedTwinNames.Contains(bone.BoneName)
                && !OverlayBoneFilter.Shows(filter, areaFamily, bone.BoneName, family, null, null, _hasArmatureBone))
                continue;

            var transform = bone.GetGameTransform(cBase, ModelBone.PoseType.Model);
            if (transform.Equals(Constants.NullTransform))
                continue;

            var position = transform.Translation.ToVector3();
            var onScreen = GizmoMath.Project(position, toClip, origin, size, out var screen);

            _frameBoneIndices[bone.BoneName] = _frameBones.Count;
            //the dot starts on the joint, PlaceDotsOnWeights moves it
            _frameBones.Add(new FrameBone(bone, position, transform.Rotation.ToQuaternion(), onScreen, screen, onScreen, screen));
        }
    }

    /// <summary>
    /// The twin a gizmo edit of <paramref name="bone"/> mirrors to, null when not mirroring.
    /// </summary>
    private string? MirrorTwinName(ModelBone bone)
        //same rule as the panel, which only mirrors with live bones shown
        => _configuration.EditorConfiguration.BoneMirroringEnabled && _configuration.EditorConfiguration.ShowLiveBones
            ? bone.TwinBone?.BoneName
            : null;

    private string? FindHoveredBone(float radius)
    {
        if (_drag != null
            || _gizmoHovered
            || Im.Window.Hovered(HoveredFlags.AnyWindow)
            || Im.Item.AnyActive
            || Im.Popup.IsOpen("##AnyPopup"u8, PopupQueryFlags.AnyPopup)
            || (Im.Mouse.AnyButtonDown && !Im.Mouse.IsClicked(MouseButton.Left)))
            return null;

        var mouse = Im.Mouse.Position;
        string? hovered = null;
        var bestDistance = radius;
        foreach (var bone in _frameBones)
        {
            if (!bone.OnScreen)
                continue;

            var distance = Vector2.Distance(mouse, bone.Screen);
            if (distance <= bestDistance)
            {
                bestDistance = distance;
                hovered = bone.Bone.BoneName;
            }
        }

        return hovered;
    }

    private void DrawDots(string? hovered, float radius)
    {
        var drawList = Im.Window.DrawList;

        //lines go to the nearest shown ancestor, so a filtered skeleton still reads as one
        foreach (var bone in _frameBones)
        {
            if (!bone.OnScreen)
                continue;

            var ancestor = OverlayBoneFilter.NearestShownAncestor(bone.Bone, static b => b.ParentBone, _isFrameBone);
            //same named bones of other partial skeletons collapse into one dot
            if (ancestor == null || ancestor.BoneName == bone.Bone.BoneName)
                continue;

            var ancestorBone = _frameBones[_frameBoneIndices[ancestor.BoneName]];
            if (ancestorBone.OnScreen)
                drawList.Shape.Line(bone.Screen, ancestorBone.Screen, LineColor, 1);
        }

        //the gizmo sits on the joint, so link the selected dot to it when they are apart
        var selectedName = _boneFocus.SelectedBoneName;
        if (selectedName != null && _frameBoneIndices.TryGetValue(selectedName, out var selectedIndex))
        {
            var selected = _frameBones[selectedIndex];
            if (selected.OnScreen && selected.JointOnScreen && Vector2.Distance(selected.Screen, selected.JointScreen) > radius)
                drawList.Shape.Line(selected.Screen, selected.JointScreen, Constants.Colors.Active, 1);
        }

        //selected bones filled, the primary one ringed in the accent colour too, as on the bone map
        var scale = ImGuiHelpers.GlobalScale;
        foreach (var bone in _frameBones)
        {
            if (!bone.OnScreen)
                continue;

            var name = bone.Bone.BoneName;
            drawList.Shape.CircleFilled(bone.Screen, radius, _boneFocus.IsSelected(name) ? Constants.Colors.Active : DotFillColor);
            drawList.Shape.Circle(bone.Screen, radius, DotOutlineColor, 1.5f);
            if (name == selectedName)
                drawList.Shape.Circle(bone.Screen, radius + 3 * scale, Constants.Colors.Active, 1.5f * scale);

            if (name == hovered)
                drawList.Shape.Circle(bone.Screen, radius + 3, DotOutlineColor, 1.5f);
        }
    }

    private void DrawGizmo(Matrix4x4 view, Matrix4x4 projection, bool orthographic, Vector2 origin, Vector2 size)
    {
        var selectedName = _boneFocus.SelectedBoneName;
        if (selectedName == null || !_frameBoneIndices.TryGetValue(selectedName, out var index))
        {
            EndDrag(true);
            _gizmoHovered = false;
            return;
        }

        var bone = _frameBones[index];
        var mode = _drag?.Mode ?? _configuration.EditorConfiguration.EditorMode switch
        {
            BoneAttribute.Rotation => BoneAttribute.Rotation,
            BoneAttribute.Scale => BoneAttribute.Scale,
            _ => BoneAttribute.Position,
        };
        var operation = mode switch
        {
            BoneAttribute.Rotation => ImGuizmoOperation.Rotate,
            BoneAttribute.Scale => ImGuizmoOperation.Scale,
            _ => ImGuizmoOperation.Translate,
        };

        //the game shows an edit a frame (or more for a new bone) later, so never re-read the pose mid-drag
        var input = _drag?.Current ?? GizmoMath.BoneMatrix(bone.Position, bone.Rotation);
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

        if (isUsing && _drag == null)
        {
            var name = bone.Bone.BoneName;
            _drag = new DragState(name, PlanDrag(name), mode, input, bone.Rotation, StartEditOf(name)) { Current = input };
            _editorManager.BeginEdit();
        }

        if (_drag != null)
        {
            if (!isUsing)
            {
                EndDrag(false);
            }
            else
            {
                //keep feeding ImGuizmo its own matrix, but don't re-apply (and fire template events) while the mouse is still
                var moved = matrix != _drag.Current;
                _drag.Current = matrix;
                if (moved || !_drag.Applied)
                    ApplyDrag(_drag);
            }
        }

        if (_gizmoHovered || isUsing)
            Im.Mouse.WantCaptureNextFrame(true);
    }

    private void ApplyDrag(DragState drag)
    {
        //edits are computed from the values captured at drag start, never accumulated frame to frame
        var edit = new BoneTransform(drag.StartEdit);
        bool changed;
        switch (drag.Mode)
        {
            case BoneAttribute.Rotation:
                edit.Rotation = GizmoMath.RotatedRotation(drag.StartEdit.Rotation, drag.StartModelRotation, drag.Start, drag.Current);
                changed = edit.Rotation != drag.StartEdit.Rotation;
                break;
            case BoneAttribute.Scale:
                edit.Scaling = GizmoMath.ScaledScaling(drag.StartEdit.Scaling, drag.Start, drag.Current);
                changed = edit.Scaling != drag.StartEdit.Scaling;
                break;
            default:
                edit.Translation = GizmoMath.MovedTranslation(drag.StartEdit.Translation, drag.StartModelRotation, drag.Start, drag.Current);
                changed = edit.Translation != drag.StartEdit.Translation;
                break;
        }

        //a click without moving must not touch the template; once something was applied, dragging back restores the start values
        if (!changed && !drag.Applied)
            return;

        //every other selected bone takes the change the primary took, from its own start values; a turn in its own frame, as the
        //primary's euler angles can jump to another branch mid-drag
        var value = MultiBoneEdit.ValueOf(edit, drag.Mode);
        var kind = drag.Mode == BoneAttribute.Rotation ? MultiBoneEdit.Kind.Turn : MultiBoneEdit.Kind.PerAxis;
        foreach (var target in drag.Targets)
        {
            var transform = target.Plan.Bone == drag.BoneName
                ? edit
                : MultiBoneEdit.Apply(drag.Mode, drag.StartEdit, edit, value, target.StartEdit, kind);
            _editorManager.ModifyBoneTransformMirrored(target.Plan.Bone, transform, target.Plan.Twin, target.Plan.LinkBone, target.MirrorToTwin,
                target.Plan.LinkTwin);
        }

        drag.Applied = true;
    }

    /// <summary>
    /// What a drag of the primary bone <paramref name="primary"/>'s gizmo writes: every selected bone, primary first, with the twins
    /// and scale followers that mirror or follow it, each bone once (<see cref="MultiBoneEdit.Plan"/>), and their values now.
    /// </summary>
    private List<DragTarget> PlanDrag(string primary)
    {
        var rootEditing = _configuration.EditorConfiguration.RootPositionEditingEnabled;
        var bones = MultiBoneEdit.PrimaryFirst(_boneFocus.SelectedBones, primary);
        //only bones this skeleton has, and root bones only when the settings allow editing them, as everywhere else
        bones.RemoveAll(name => name != primary
            && (!_bonesByName.ContainsKey(name) || (!rootEditing && BoneData.GetBoneFamily(name) == BoneData.BoneFamily.Root)));

        var targets = new List<DragTarget>();
        foreach (var target in MultiBoneEdit.Plan(bones, _twinName))
        {
            var mirror = _bonesByName.TryGetValue(target.Bone, out var bone) ? bone.MirrorToTwin : null;
            targets.Add(new DragTarget(target, mirror, StartEditOf(target.Bone)));
        }

        return targets;
    }

    /// <summary> A copy of the bone's values in the edited template, the default for a bone it doesn't have. </summary>
    private BoneTransform StartEditOf(string boneName)
        => _editorManager.CurrentlyEditedTemplate?.Bones.TryGetValue(boneName, out var existing) == true && existing != null
            ? new BoneTransform(existing)
            : new BoneTransform();

    /// <summary>
    /// Ends a drag in progress. <paramref name="resetGizmo"/> also clears ImGuizmo's "using" state when the drag
    /// is cut short (ImGuizmo still thinks the mouse is holding it).
    /// </summary>
    private void EndDrag(bool resetGizmo)
    {
        if (_drag == null)
            return;

        _drag = null;
        _editorManager.EndEdit();

        if (resetGizmo)
            ResetGizmo();
    }

    /// <summary> Clears ImGuizmo's "using" state, for a drag cut short while ImGuizmo still thinks the mouse is holding it. </summary>
    private static void ResetGizmo()
    {
        ImGuizmo.SetID(GizmoId);
        ImGuizmo.Enable(false);
        ImGuizmo.Enable(true);
        ImGuizmo.SetID(-1);
    }

    [LibraryImport(Im.Version.CImGuiLibrary, EntryPoint = "igBringWindowToDisplayBack")]
    private static partial void BringWindowToDisplayBack(Im.Native.Internal.Window* window);

    /// <param name="Position"> The joint, where the gizmo goes. </param>
    /// <param name="OnScreen"> Whether the dot is on screen; the dot sits at the centre of the bone's weights or on the joint. </param>
    private readonly record struct FrameBone(ModelBone Bone, Vector3 Position, Quaternion Rotation, bool JointOnScreen, Vector2 JointScreen,
        bool OnScreen, Vector2 Screen);

    /// <param name="Plan"> The bone and what its edit also writes. </param>
    /// <param name="MirrorToTwin"> The bone's <see cref="ModelBone.MirrorToTwin"/>. </param>
    /// <param name="StartEdit"> The bone's values when the drag began. </param>
    private readonly record struct DragTarget(MultiBoneEdit.Target Plan, Matrix4x4? MirrorToTwin, BoneTransform StartEdit);

    /// <param name="boneName"> The primary bone, the one the gizmo sits on. </param>
    /// <param name="targets"> Every bone the drag edits, the primary among them (<see cref="PlanDrag"/>). </param>
    private sealed class DragState(string boneName, List<DragTarget> targets, BoneAttribute mode, Matrix4x4 start,
        Quaternion startModelRotation, BoneTransform startEdit)
    {
        public string BoneName { get; } = boneName;
        public List<DragTarget> Targets { get; } = targets;
        public BoneAttribute Mode { get; } = mode;
        public Matrix4x4 Start { get; } = start;
        public Quaternion StartModelRotation { get; } = startModelRotation;
        public BoneTransform StartEdit { get; } = startEdit;
        public Matrix4x4 Current { get; set; }
        public bool Applied { get; set; }
    }
}
