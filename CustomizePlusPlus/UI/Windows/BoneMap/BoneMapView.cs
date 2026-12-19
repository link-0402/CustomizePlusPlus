// Adapted from Instant Pose (same author) and Brio by Etheirys and contributors, GPL-3.0; see THIRD-PARTY-NOTICES.md
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Interop;

namespace CustomizePlusPlus.UI.Windows.BoneMap;

/// <summary>
/// Draws the bone map's pictures with a clickable dot per shown bone, Instant Pose's <c>DrawMap</c> on ImSharp: a line from each dot to
/// the nearest ancestor with a dot on the same picture (none for handles and extras, nor to them), the nearest dot within reach takes the mouse.
/// </summary>
internal sealed class BoneMapView
{
    private static readonly Vector4 DotShadowColor = new(0, 0, 0, 0.75f);
    private static readonly Vector4 DotFillColor = new(0.12f, 0.12f, 0.12f, 0.9f);
    private static readonly Vector4 DotOutlineColor = new(1, 1, 1, 0.8f);

    private readonly ITextureProvider _textures;
    private readonly List<Dot> _dots = new();
    private readonly List<Vector2> _dotPositions = new();
    private readonly Dictionary<(int Picture, string Bone), Vector2> _placed = new();

    public BoneMapView(ITextureProvider textures)
    {
        _textures = textures;
    }

    /// <summary> The bones that got a dot in the last <see cref="Draw"/>, for a Shift+click's bones below. </summary>
    public IEnumerable<string> DotBones
        => _dots.Select(dot => dot.Bone);

    /// <summary>
    /// Draws <paramref name="placements"/> over an area of <paramref name="size"/> at the cursor and returns whether the area was
    /// clicked this frame: on the dot <paramref name="hovered"/> names, or on empty space when that is null.
    /// </summary>
    /// <param name="shown"> Whether a bone gets a dot. </param>
    /// <param name="edited"> Whether a bone's dot is marked edited. </param>
    /// <param name="parentOf"> A bone's parent, for the lines. </param>
    /// <param name="selected"> Whether a bone is selected, filled. </param>
    /// <param name="primary"> The primary selected bone, ringed. </param>
    /// <param name="twin"> Whether a bone is the twin an edit mirrors to, marked with a pip. </param>
    /// <param name="hovered"> The bone under the mouse, null if none. </param>
    /// <param name="mirrorEdit">
    /// Whether mirror editing is on: the pictures' extras take the place of the right side twins (<see cref="BoneMapLayout.Place"/>), and a left
    /// bone's dot also stands for its twin, selected, primary or edited, or alone when the skeleton has only the twin.
    /// </param>
    public bool Draw(IReadOnlyList<BoneMapPlacement> placements, Vector2 size, bool swapSides, Func<string, bool> shown,
        Func<string, bool> edited, Func<string, string?> parentOf, Func<string, bool> selected, string? primary, Func<string, bool> twin,
        out string? hovered, bool mirrorEdit = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var radius = 6 * scale;
        var origin = Im.Cursor.ScreenPosition;
        _dots.Clear();
        _dotPositions.Clear();
        _placed.Clear();

        Im.InvisibleButton("##boneMap"u8, Vector2.Max(size, Vector2.One));
        var areaHovered = Im.Item.Hovered();
        var clicked = Im.Item.Clicked();
        var drawList = Im.Window.DrawList;

        for (var i = 0; i < placements.Count; ++i)
        {
            var placement = placements[i];
            var min = origin + placement.Origin;
            var image = _textures.GetFromManifestResource(typeof(BoneMapView).Assembly, BoneMapLayout.Resource(placement.Section)).GetWrapOrEmpty();
            drawList.Image(image.Id, min, min + placement.Section.Size * placement.Scale);

            foreach (var spot in BoneMapLayout.Placed(placement.Section, swapSides, mirrorEdit))
            {
                //with mirror editing on, a left bone's dot stands for its right side twin too, which has none of its own
                var bone = spot.Bone;
                var other = mirrorEdit ? BoneMapLayout.Twin(bone) : null;
                if (!shown(bone))
                {
                    if (other == null || !shown(other))
                        continue;

                    (bone, other) = (other, bone);
                }

                var at = min + spot.Position * placement.Scale;
                //an extra sits on the other half from today's dots, so it neither draws a line nor ends one
                var noLines = spot.Handle || spot.Extra;
                _dots.Add(new Dot(bone, other, i, at, noLines));
                _dotPositions.Add(at);
                if (!noLines)
                    _placed.TryAdd((i, bone), at);
            }
        }

        var hover = areaHovered ? BoneMapLayout.Nearest(_dotPositions, Im.Mouse.Position, 14 * scale) : -1;

        //lines first, from each dot to the nearest ancestor with a dot on the same picture
        var lineColor = Im.Color.Get(ImGuiColor.TextDisabled).ToVector() with { W = 0.6f };
        foreach (var dot in _dots)
        {
            if (dot.NoLines)
                continue;

            var picture = dot.Picture;
            var ancestor = OverlayBoneFilter.NearestShownAncestor(dot.Bone, parentOf, bone => _placed.ContainsKey((picture, bone)));
            if (ancestor == null || ancestor == dot.Bone)
                continue;

            var above = _placed[(picture, ancestor)];
            var along = above - dot.At;
            if (along.LengthSquared() <= radius * radius * 4)
                continue;

            var step = Vector2.Normalize(along) * radius;
            drawList.Shape.Line(dot.At + step, above - step, lineColor, scale);
        }

        var editedColor = Im.Color.Get(ImGuiColor.CheckMark).ToVector();
        var textColor = Im.Color.Get(ImGuiColor.Text).ToVector();
        for (var i = 0; i < _dots.Count; ++i)
        {
            var dot = _dots[i];
            var isEdited = edited(dot.Bone) || (dot.Twin != null && edited(dot.Twin));
            drawList.Shape.CircleFilled(dot.At, radius + 1.5f * scale, DotShadowColor);
            drawList.Shape.CircleFilled(dot.At, radius, DotFillColor);
            //selected: filled in the accent colour; the twin a selected bone's edit mirrors to: an accent pip in the middle
            if (selected(dot.Bone) || (dot.Twin != null && selected(dot.Twin)))
                drawList.Shape.CircleFilled(dot.At, radius - 1.5f * scale, Constants.Colors.Active);
            else if (twin(dot.Bone))
                drawList.Shape.CircleFilled(dot.At, radius * 0.4f, Constants.Colors.Active);
            drawList.Shape.Circle(dot.At, radius, isEdited ? editedColor : DotOutlineColor, (isEdited ? 2.5f : 1.5f) * scale);
            if (primary != null && (dot.Bone == primary || dot.Twin == primary))
                drawList.Shape.Circle(dot.At, radius + 3 * scale, Constants.Colors.Active, 1.5f * scale);
            if (i == hover)
                drawList.Shape.Circle(dot.At, radius + 1 * scale, textColor, 1.5f * scale);
        }

        //a dot that shows its selected twin answers for the twin, so a Ctrl+click can take the twin out of the selection
        hovered = null;
        if (hover >= 0)
        {
            var dot = _dots[hover];
            hovered = !selected(dot.Bone) && dot.Twin != null && selected(dot.Twin) ? dot.Twin : dot.Bone;
        }

        if (hovered != null)
        {
            using (Im.Tooltip.Begin())
            {
                Im.Text(BoneData.GetBoneDisplayName(hovered));
                Im.Text(hovered, Im.Color.Get(ImGuiColor.TextDisabled));
            }
        }

        return clicked;
    }

    /// <summary>
    /// The race and sex id of the character <paramref name="identifier"/> names, read from its draw object (801 for c0801); 0 when it
    /// isn't drawn or isn't a human. Taken from the game rather than a skeleton path, which a mod's redirect can rename.
    /// </summary>
    public static unsafe ushort RaceSexId(ActorObjectManager objects, ActorIdentifier identifier)
    {
        if (!objects.TryGetValue(identifier, out var data))
            return 0;

        //in GPose the same identifier has two objects, the GPose copy comes last
        for (var i = data.Objects.Count - 1; i >= 0; --i)
        {
            var actor = data.Objects[i];
            if (!actor.Valid || !actor.IsRenderedByGame() || actor.Model.AsCharacterBase == null)
                continue;

            var cBase = actor.Model.AsCharacterBase;
            return cBase->GetModelType() == CharacterBase.ModelType.Human ? ((Human*)cBase)->RaceSexId : (ushort)0;
        }

        return 0;
    }

    /// <summary> A drawn dot: its bone, the twin it also stands for with mirror editing on, its picture and where it is. </summary>
    private readonly record struct Dot(string Bone, string? Twin, int Picture, Vector2 At, bool NoLines);
}
