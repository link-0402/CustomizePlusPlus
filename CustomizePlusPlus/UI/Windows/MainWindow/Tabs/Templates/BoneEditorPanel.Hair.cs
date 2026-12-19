// Adapted from Instant Pose (same author) and Brio by Etheirys and contributors, GPL-3.0; see THIRD-PARTY-NOTICES.md
using CustomizePlusPlus.Armatures.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Extensions;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.UI.Windows.BoneMap;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private static readonly Vector4 HairDotShadowColor = new(0, 0, 0, 0.75f);
    private static readonly Vector4 HairDotFillColor = new(0.12f, 0.12f, 0.12f, 0.9f);
    private static readonly Vector4 HairDotOutlineColor = new(1, 1, 1, 0.8f);

    //the Hair page's spoke angles by each chain's first bone, and the skeleton they were taken from: a rebuild replaces its bones
    private readonly Dictionary<string, float?> _hairAngles = new(StringComparer.Ordinal);
    private WeakReference<ModelBone>? _hairAnglesFrom;

    //the skeleton and overflow the Hair page was last centred for
    private WeakReference<ModelBone>? _hairCentredFor;
    private (bool X, bool Y) _hairOverflow;

    //the Hair page's chains and what they were built from
    private List<HairChain>? _hairChains;
    private WeakReference<ModelBone>? _hairChainsFrom;
    private int _hairChainsRows;
    private string _hairChainsRace = string.Empty;

    private readonly List<string> _hairDots = new();
    private readonly List<Vector2> _hairDotPositions = new();
    private readonly Dictionary<string, Vector2> _hairDotAt = new(StringComparer.Ordinal);

    /// <summary>
    /// The Hair page's chains (<see cref="HairChains"/>) of the preview skeleton's shown bones, null without a loaded preview skeleton
    /// shown as the bone list (editing not started, Show Live Bones off, the skeleton not loaded yet).
    /// </summary>
    private List<HairChain>? HairPageChains(out Armature? armature)
    {
        armature = null;
        if (!_rowsFromSkeleton || !_hasLiveSkeleton || _liveBones.Count == 0 || _editorManager.EditorProfile is not { Armatures.Count: > 0 } profile)
            return null;

        armature = profile.Armatures[0];
        //built once per skeleton, bone list and race, not every frame
        var skeleton = armature.MainRootBone;
        if (_hairChains != null && IsSkeleton(_hairChainsFrom, skeleton) && _hairChainsRows == _rows.Count && _hairChainsRace == _race)
            return _hairChains;

        //the hair's partial skeleton by its slot: a human's partial 2
        var human = _race.Length > 0;
        var bones = new List<HairBone>();
        foreach (var bone in armature.GetAllBones())
        {
            if (!IsOwnBone(bone))
                continue;

            bones.Add(new HairBone(bone.BoneName, _parentOf(bone.BoneName), human && bone.PartialSkeletonIndex == 2));
        }

        _hairChains = HairChains.Build(bones, _isShown);
        _hairChainsFrom = new WeakReference<ModelBone>(skeleton);
        _hairChainsRows = _rows.Count;
        _hairChainsRace = _race;
        return _hairChains;
    }

    /// <summary> Whether <paramref name="bone"/> is a bone of its own: a partial's first bone stands for the bone it hangs from in another partial (the hair's j_kao). </summary>
    private static bool IsOwnBone(ModelBone bone)
        => bone.PartialSkeletonIndex == 0 || bone.BoneIndex > 0;

    /// <summary> Whether the Hair page has a dot for <paramref name="bone"/>. </summary>
    private bool OnHairPage(string bone)
        => HairPageChains(out _) is { } chains && chains.Any(chain => chain.Bones.Contains(bone));

    /// <summary>
    /// The Hair page: the hair's bones seen from above (<see cref="HairScalp"/>), as Instant Pose's Hair page. A dashed head circle has the
    /// front up and the character's left on the left; each chain is a spoke of dots running out from the circle at the angle its strand hung
    /// around the head when the page first showed this skeleton, and a branch leaves the dot it forks from on a spoke of its own. The dots
    /// look and answer as on the Body and Face pages; the page scrolls when the hair has more chains or bones than fit.
    /// </summary>
    private void DrawHairPage()
    {
        var chains = HairPageChains(out var armature);
        if (chains == null || chains.Count == 0 || armature == null)
        {
            Im.TextWrapped(chains != null
                ? "This skeleton has no hair bones."
                : _rowsFromSkeleton
                    ? "The preview character's skeleton isn't loaded yet."
                    : MissingBonesHint("This skeleton has no hair bones."));
            return;
        }

        //where each chain hangs is taken once per skeleton (again when a chain is new), so editing a strand never moves the spokes under the
        //mouse; a pose not read yet is tried again on the next frame
        var skeleton = armature.MainRootBone;
        if (!IsSkeleton(_hairAnglesFrom, skeleton) || chains.Any(chain => !_hairAngles.ContainsKey(chain.Bones[0])))
        {
            _hairAngles.Clear();
            _hairAnglesFrom = null;
            if (ReadHairPositions(armature, chains) is { } positions && HairScalp.Angles(chains, positions) is { } taken)
            {
                foreach (var (bone, angle) in taken)
                    _hairAngles[bone] = angle;
                _hairAnglesFrom = new WeakReference<ModelBone>(skeleton);
            }
        }

        using var child = Im.Child.Begin("##HairPage"u8, Im.ContentRegion.Available, false, WindowFlags.HorizontalScrollbar);
        if (!child)
            return;

        var scale = ImGuiHelpers.GlobalScale;
        var available = Vector2.Max(Im.ContentRegion.Available, Vector2.One);
        var pad = 10 * scale;
        var labelHeight = Im.Style.TextHeight;
        var radius = 6 * scale;
        var minSep = 2.6f * radius;
        var minHead = 30 * scale;

        //the step between a spoke's dots fits the deepest dot in the page's shorter side when it can, between a tight and a loose spacing
        var head = HairScalp.HeadRadius(chains.Count, minSep, minHead);
        var deepest = HairScalp.Steps(chains).Values.Max();
        var room = MathF.Min(available.X, available.Y) / 2 - pad - labelHeight - head;
        var step = deepest > 0 ? Math.Clamp(room / deepest, 18 * scale, 30 * scale) : 30 * scale;
        var layout = HairScalp.Place(chains, [.. chains.Select(chain => _hairAngles.GetValueOrDefault(chain.Bones[0]))], minSep, step, minHead);

        var origin = Im.Cursor.ScreenPosition;
        var size = Vector2.Max(available, new Vector2(2 * (layout.Reach + pad + labelHeight)));
        Im.InvisibleButton("##hairMap"u8, size);
        var areaHovered = Im.Item.Hovered();
        var clicked = Im.Item.Clicked();
        var drawList = Im.Window.DrawList;
        var centre = origin + size / 2;

        //a page larger than the pane opens scrolled to the head, once per skeleton and overflow, so the user's own scrolling stays
        var overflow = (size.X > available.X, size.Y > available.Y);
        if (!IsSkeleton(_hairCentredFor, skeleton) || overflow != _hairOverflow)
        {
            _hairCentredFor = new WeakReference<ModelBone>(skeleton);
            _hairOverflow = overflow;
            if (overflow.Item1)
                Im.Scroll.X = (size.X - available.X) / 2;
            if (overflow.Item2)
                Im.Scroll.Y = (size.Y - available.Y) / 2;
        }

        _hairDots.Clear();
        _hairDotPositions.Clear();
        _hairDotAt.Clear();
        foreach (var chain in chains)
        {
            foreach (var bone in chain.Bones)
            {
                var at = centre + layout.At[bone];
                _hairDots.Add(bone);
                _hairDotPositions.Add(at);
                _hairDotAt[bone] = at;
            }
        }

        var hover = areaHovered ? BoneMapLayout.Nearest(_hairDotPositions, Im.Mouse.Position, 14 * scale) : -1;

        //the head first: a dashed circle, the front named above the spokes and the back below
        var headColor = Im.Color.Get(ImGuiColor.TextDisabled).ToVector() with { W = 0.6f };
        var dashes = Math.Max(16, (int)(layout.HeadRadius * MathF.PI / (4 * scale)));
        for (var i = 0; i < dashes; ++i)
        {
            var from = i * 2 * MathF.PI / dashes;
            var to = (i + 0.5f) * 2 * MathF.PI / dashes;
            drawList.Shape.Line(centre + new Vector2(MathF.Sin(from), -MathF.Cos(from)) * layout.HeadRadius,
                centre + new Vector2(MathF.Sin(to), -MathF.Cos(to)) * layout.HeadRadius, headColor, scale);
        }

        var labelColor = Im.Color.Get(ImGuiColor.TextDisabled);
        drawList.Text(new Vector2(centre.X - Im.Font.CalculateSize("front"u8).X / 2, centre.Y - layout.Reach - pad - labelHeight), labelColor, "front"u8);
        drawList.Text(new Vector2(centre.X - Im.Font.CalculateSize("back"u8).X / 2, centre.Y + layout.Reach + pad), labelColor, "back"u8);

        //lines next: out along each spoke, and from a fork's bone to its branch's first dot
        var lineColor = Im.Color.Get(ImGuiColor.TextDisabled).ToVector() with { W = 0.6f };
        void Join(Vector2 from, string bone)
        {
            var to = _hairDotAt[bone];
            var along = to - from;
            if (along.LengthSquared() <= radius * radius * 4)
                return;

            var inset = Vector2.Normalize(along) * radius;
            drawList.Shape.Line(from + inset, to - inset, lineColor, scale);
        }

        foreach (var chain in chains)
        {
            if (chain.From != null && _hairDotAt.TryGetValue(chain.From, out var fork))
                Join(fork, chain.Bones[0]);
            for (var i = 1; i < chain.Bones.Count; ++i)
                Join(_hairDotAt[chain.Bones[i - 1]], chain.Bones[i]);
        }

        //the twins edits of the selected bones mirror to, for the pips, as on the Body and Face pages
        _mirrorTwins.Clear();
        foreach (var target in PlanSelectionEdit())
        {
            if (target.Twin != null)
                _mirrorTwins.Add(target.Twin);
        }

        //the dots as BoneMapView draws them
        var primary = _boneFocus.SelectedBoneName;
        var editedColor = Im.Color.Get(ImGuiColor.CheckMark).ToVector();
        var textColor = Im.Color.Get(ImGuiColor.Text).ToVector();
        for (var i = 0; i < _hairDots.Count; ++i)
        {
            var bone = _hairDots[i];
            var at = _hairDotPositions[i];
            var isEdited = IsEdited(bone);
            drawList.Shape.CircleFilled(at, radius + 1.5f * scale, HairDotShadowColor);
            drawList.Shape.CircleFilled(at, radius, HairDotFillColor);
            if (_isSelected(bone))
                drawList.Shape.CircleFilled(at, radius - 1.5f * scale, Constants.Colors.Active);
            else if (_isMirrorTwin(bone))
                drawList.Shape.CircleFilled(at, radius * 0.4f, Constants.Colors.Active);
            drawList.Shape.Circle(at, radius, isEdited ? editedColor : HairDotOutlineColor, (isEdited ? 2.5f : 1.5f) * scale);
            if (bone == primary)
                drawList.Shape.Circle(at, radius + 3 * scale, Constants.Colors.Active, 1.5f * scale);
            if (i == hover)
                drawList.Shape.Circle(at, radius + 1 * scale, textColor, 1.5f * scale);
        }

        var hovered = hover >= 0 ? _hairDots[hover] : null;
        if (hovered != null)
        {
            _boneFocus.Hover(hovered);
            using (Im.Tooltip.Begin())
            {
                Im.Text(BoneData.GetBoneDisplayName(hovered));
                Im.Text(hovered, Im.Color.Get(ImGuiColor.TextDisabled));
            }
        }

        //Shift picks the bones below among this page's dots
        if (clicked)
            ClickBone(hovered, _hairDots);
    }

    private static bool IsSkeleton(WeakReference<ModelBone>? held, ModelBone skeleton)
        => held != null && held.TryGetTarget(out var target) && target == skeleton;

    /// <summary>
    /// The model space positions of the hair's bones and of <see cref="HairScalp.FrameBones"/> in the preview character's current pose,
    /// read as the bone gizmo reads them; bones not read are left out. Null when the character isn't drawn.
    /// </summary>
    private unsafe Dictionary<string, Vector3>? ReadHairPositions(Armature armature, List<HairChain> chains)
    {
        var cBase = PreviewCharacterBase(armature);
        if (cBase == null || cBase->Skeleton == null)
            return null;

        var wanted = new HashSet<string>(HairScalp.FrameBones, StringComparer.Ordinal);
        foreach (var chain in chains)
            wanted.UnionWith(chain.Bones);

        var partials = cBase->Skeleton->PartialSkeletonCount;
        var at = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        foreach (var bone in armature.GetAllBones())
        {
            if (!IsOwnBone(bone) || bone.PartialSkeletonIndex >= partials || !wanted.Contains(bone.BoneName) || at.ContainsKey(bone.BoneName))
                continue;

            var transform = bone.GetGameTransform(cBase, ModelBone.PoseType.Model);
            if (!transform.Equals(Constants.NullTransform))
                at[bone.BoneName] = transform.Translation.ToVector3();
        }

        return at;
    }

    /// <summary> The drawn character <paramref name="armature"/> belongs to, as the bone gizmo finds it; the GPose copy when there is one. </summary>
    private unsafe CharacterBase* PreviewCharacterBase(Armature armature)
    {
        if (!_objectManager.TryGetValue(armature.ActorIdentifier, out var data))
            return null;

        //in GPose the same identifier has two objects, the GPose copy comes last
        for (var i = data.Objects.Count - 1; i >= 0; --i)
        {
            var actor = data.Objects[i];
            if (actor.Valid && actor.IsRenderedByGame() && actor.Model.AsCharacterBase != null)
                return actor.Model.AsCharacterBase;
        }

        return null;
    }
}
