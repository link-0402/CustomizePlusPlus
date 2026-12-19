// Adapted from Instant Pose (same author) and Brio by Etheirys and contributors, GPL-3.0; see THIRD-PARTY-NOTICES.md
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.UI.Windows.BoneGizmo;
using CustomizePlusPlus.UI.Windows.BoneMap;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using System.Globalization;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Templates;

public partial class BoneEditorPanel
{
    private enum BonePage
    {
        Body,
        Face,
        Hair,
        All,
    }

    /// <summary> The Body page's bones, both sides. </summary>
    private static readonly HashSet<string> BodyPageBones = BoneMapLayout.Sections
        .SelectMany(section => BoneMapLayout.PageBones(section, false))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary> The Body page's bones with mirror editing on: its pictures' extras too, both sides. </summary>
    private static readonly HashSet<string> MirrorEditBodyPageBones = BoneMapLayout.Sections
        .SelectMany(section => BoneMapLayout.PageBones(section, true))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary> Each bone's parent in the bone table, for the map's lines without a live skeleton. </summary>
    private static Dictionary<string, string>? _tableParents;

    //the bones the editor can edit right now, rebuilt every frame from the same sources as the old bone table
    private readonly Dictionary<string, BoneEditRow> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _liveParents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _liveBones = new(StringComparer.Ordinal);
    private bool _hasLiveSkeleton;
    private bool _rowsFromSkeleton;
    private string _race = string.Empty;

    //the selected bones that were in the bone list last frame, and where that list came from
    private readonly HashSet<string> _listedSelection = new(StringComparer.Ordinal);
    private bool _listedFromSkeleton;
    private Template? _listedTemplate;

    //the twins edits of the selected bones mirror to, for the map's pips; rebuilt with the map
    private readonly HashSet<string> _mirrorTwins = new(StringComparer.Ordinal);

    private readonly Func<string, bool> _isShown;
    private readonly Func<string, bool> _isEdited;
    private readonly Func<string, string?> _parentOf;
    private readonly Func<string, bool> _isFavorite;
    private readonly Func<string, bool> _skeletonHas;
    private readonly Func<string, bool> _isSelected;
    private readonly Func<string, bool> _isMirrorTwin;
    private readonly Func<string, string?> _twinOf;
    private readonly Func<string, bool> _isKnownBone;

    private BonePage? _pendingPage;
    private int _seenSelectionVersion;
    private string? _scrollToBone;

    /// <summary>
    /// The bones the panel offers: the preview skeleton's with Show Live Bones on, else the edited template's bones (the template's own
    /// when there is no preview character). Root family bones only when root editing is enabled in the settings.
    /// </summary>
    private void CollectRows()
    {
        _rows.Clear();
        _liveParents.Clear();
        _liveBones.Clear();
        _hasLiveSkeleton = false;
        _race = string.Empty;

        _rowsFromSkeleton = false;

        IEnumerable<BoneEditRow> rows;
        if (_editorManager.IsEditorActive && _editorManager.EditorProfile != null && _editorManager.EditorProfile.Armatures.Count > 0)
        {
            var armature = _editorManager.EditorProfile.Armatures[0];
            _rowsFromSkeleton = _isShowLiveBones;
            rows = _isShowLiveBones
                ? armature.GetAllBones().Select(x => new BoneEditRow(x))
                : armature.BoneTemplateBinding.Where(x => x.Value.Bones.ContainsKey(x.Key))
                    .Select(x => new BoneEditRow(x.Key, x.Value.Bones[x.Key]));

            foreach (var bone in armature.GetAllBones())
            {
                _liveBones.Add(bone.BoneName);
                if (bone.ParentBone is { } parent)
                    _liveParents.TryAdd(bone.BoneName, parent.BoneName);
            }

            _hasLiveSkeleton = armature.IsBuilt;
            _race = BoneMapLayout.RaceCode(BoneMapView.RaceSexId(_objectManager, armature.ActorIdentifier));
        }
        else
        {
            rows = ((Template)_fileSystem.Selection.Selection!.Value).Bones.Select(x => new BoneEditRow(x.Key, x.Value));
        }

        foreach (var row in rows)
        {
            if (!IsRootHidden(row.BoneCodeName))
                _rows.TryAdd(row.BoneCodeName, row);
        }

        //with the template as the source, resetting a selected bone (or dragging it back to default) removes it from the template;
        //keep it with default values while it stays selected, so the inspector and its dot don't vanish mid-edit
        //only a bone this template listed counts, not one the live skeleton or another template listed
        var template = _editorManager.CurrentlyEditedTemplate;
        if (_rowsFromSkeleton != _listedFromSkeleton || template != _listedTemplate)
            _listedSelection.Clear();
        _listedFromSkeleton = _rowsFromSkeleton;
        _listedTemplate = template;

        foreach (var selected in _boneFocus.SelectedBones)
        {
            if (_editorManager.IsEditorActive && !_rowsFromSkeleton && _listedSelection.Contains(selected) && !_rows.ContainsKey(selected) && !IsRootHidden(selected))
                _rows[selected] = new BoneEditRow(selected, new BoneTransform());
        }

        //a new template or a rebuilt skeleton: bones neither the skeleton nor the bone list has leave the selection; only once the
        //skeleton is loaded, a skeleton still loading would empty it
        if (_hasLiveSkeleton && _liveBones.Count > 0)
        {
            //a selection pruned here doesn't switch the page, one made outside the panel since the last frame still does
            var version = _boneFocus.SelectionVersion;
            _boneFocus.Keep(_isKnownBone);
            if (_seenSelectionVersion == version)
                _seenSelectionVersion = _boneFocus.SelectionVersion;
        }

        _listedSelection.Clear();
        foreach (var selected in _boneFocus.SelectedBones)
        {
            if (_rows.ContainsKey(selected))
                _listedSelection.Add(selected);
        }
    }

    /// <summary>
    /// Why bones are missing from the bone list: editing not started, Show Live Bones off, the preview skeleton not loaded, else
    /// <paramref name="skeletonLacks"/> (the skeleton doesn't have them).
    /// </summary>
    private string MissingBonesHint(string skeletonLacks)
    {
        if (!IsEditorActive)
            return "Start bone editing to see every bone.";
        if (!_isShowLiveBones)
            return "Switch Show Live Bones on to see every bone.";
        return _rowsFromSkeleton ? skeletonLacks : "The preview character's skeleton isn't loaded yet.";
    }

    private bool IsRootHidden(string bone)
        => !_configuration.EditorConfiguration.RootPositionEditingEnabled && BoneData.GetBoneFamily(bone) == BoneData.BoneFamily.Root;

    private bool IsShown(string bone)
        => _rows.ContainsKey(bone);

    private bool IsEdited(string bone)
        => _rows.TryGetValue(bone, out var row) && row.Transform.IsEdited(true);

    private string? ParentOf(string bone)
    {
        if (_hasLiveSkeleton)
            return _liveParents.GetValueOrDefault(bone);

        if (_tableParents == null)
        {
            _tableParents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var parent in BoneData.GetBoneCodenames())
            {
                foreach (var child in BoneData.GetChildren(parent))
                    _tableParents.TryAdd(child, parent);
            }
        }

        return _tableParents.GetValueOrDefault(bone);
    }

    /// <summary> The twin an edit of the primary bone <paramref name="primary"/> mirrors to, from the plan of the edit; null for none. </summary>
    private string? PrimaryTwin(string primary)
    {
        foreach (var target in PlanSelectionEdit())
        {
            if (target.Bone == primary)
                return target.Twin;
        }

        return null;
    }

    /// <summary>
    /// Whether the map shows its mirror editing layout (extra dots on the twin half): only while edits really mirror, which needs the live
    /// skeleton's rows (<see cref="TwinOf"/>).
    /// </summary>
    private bool MirrorEditMap
        => _isMirrorModeEnabled && _rowsFromSkeleton;

    /// <summary> The twin an edit of <paramref name="bone"/> mirrors to, null when it doesn't. </summary>
    private string? TwinOf(string bone)
        => _isMirrorModeEnabled && _rows.TryGetValue(bone, out var row) ? row.Basis?.TwinBone?.BoneName : null;

    /// <summary>
    /// What an edit of the primary bone writes: every selected bone, primary first, with the twins and scale followers that mirror or
    /// follow it, each bone once (<see cref="MultiBoneEdit.Plan"/>). Bones hidden by the root setting stay out.
    /// </summary>
    private List<MultiBoneEdit.Target> PlanSelectionEdit()
    {
        if (_boneFocus.SelectedBoneName is not { } primary)
            return [];

        var bones = MultiBoneEdit.PrimaryFirst(_boneFocus.SelectedBones, primary);
        bones.RemoveAll(IsRootHidden);
        return MultiBoneEdit.Plan(bones, _twinOf);
    }

    /// <summary>
    /// A click on <paramref name="bone"/> from inside the panel, which never switches the page: Ctrl adds or removes it, Shift picks
    /// it with the bones of <paramref name="shown"/> below it. A click on empty space (null) clears the selection without either key.
    /// </summary>
    private void ClickBone(string? bone, IEnumerable<string> shown)
    {
        var ctrl = Im.Io.KeyControl;
        var shift = Im.Io.KeyShift;
        if (bone != null)
            _boneFocus.Click(bone, ctrl, shift, shown, _parentOf);
        else if (!ctrl && !shift)
            _boneFocus.Clear();
        _seenSelectionVersion = _boneFocus.SelectionVersion;
    }

    /// <summary> Shows the page with the bone selected outside the panel (a dot on the character): Body, Face, else All bones. </summary>
    private void FollowSelection(BoneMapSection face)
    {
        if (_boneFocus.SelectionVersion == _seenSelectionVersion)
            return;

        _seenSelectionVersion = _boneFocus.SelectionVersion;
        var selected = _boneFocus.SelectedBoneName;
        if (selected == null || !_rows.ContainsKey(selected))
            return;

        if ((MirrorEditMap ? MirrorEditBodyPageBones : BodyPageBones).Contains(selected))
        {
            _pendingPage = BonePage.Body;
        }
        else if (BoneMapLayout.PageBones(face, MirrorEditMap).Contains(selected))
        {
            _pendingPage = BonePage.Face;
        }
        else if (OnHairPage(selected))
        {
            _pendingPage = BonePage.Hair;
        }
        else
        {
            _pendingPage = BonePage.All;
            _scrollToBone = selected;
        }
    }

    /// <summary> Whether the skeleton has a bone: the preview skeleton when there is one (Viera ears), else the bone list. </summary>
    private bool SkeletonHas(string bone)
        => _hasLiveSkeleton ? _liveBones.Contains(bone) : _rows.ContainsKey(bone);

    private void DrawBonePages()
    {
        var face = BoneMapLayout.FaceSection(_race, _skeletonHas);
        FollowSelection(face);

        var page = BonePage.Body;
        using (var bar = Im.TabBar.Begin("##BonePages"u8))
        {
            if (bar)
            {
                if (DrawPageTab("Body"u8, BonePage.Body))
                    page = BonePage.Body;
                if (DrawPageTab("Face"u8, BonePage.Face))
                    page = BonePage.Face;
                if (DrawPageTab("Hair"u8, BonePage.Hair))
                    page = BonePage.Hair;
                if (DrawPageTab("All bones"u8, BonePage.All))
                    page = BonePage.All;
            }
        }

        _pendingPage = null;

        var scale = ImGuiHelpers.GlobalScale;
        var spacing = Im.Style.ItemSpacing;
        var available = Im.ContentRegion.Available;
        available.Y = MathF.Max(available.Y, Im.Style.FrameHeightWithSpacing * 12);

        //the inspector needs room for its buttons, three sliders and the scale's "All"
        var inspectorWidth = 440 * scale;
        var sideBySide = available.X >= inspectorWidth + 280 * scale;
        Vector2 pageSize, inspectorSize;
        if (sideBySide)
        {
            pageSize = new Vector2(available.X - inspectorWidth - spacing.X, available.Y);
            inspectorSize = new Vector2(inspectorWidth, available.Y);
        }
        else
        {
            var pageHeight = MathF.Max(220 * scale, available.Y * 0.55f);
            pageSize = new Vector2(available.X, pageHeight);
            inspectorSize = new Vector2(available.X, MathF.Max(available.Y - pageHeight - spacing.Y, Im.Style.FrameHeightWithSpacing * 8));
        }

        using (var child = Im.Child.Begin("##BonePage"u8, pageSize))
        {
            if (child)
            {
                if (page == BonePage.All)
                    DrawAllBones();
                else if (page == BonePage.Hair)
                    DrawHairPage();
                else
                    DrawMapPage(page, face);
            }
        }

        if (sideBySide)
            Im.Line.Same();

        using (var child = Im.Child.Begin("##BoneInspector"u8, inspectorSize, true))
        {
            if (child)
                DrawInspector();
        }
    }

    private bool DrawPageTab(ReadOnlySpan<byte> label, BonePage page)
    {
        using var item = Im.TabBar.BeginItem(label, _pendingPage == page ? TabItemFlags.SetSelected : TabItemFlags.None);
        return item;
    }

    private void DrawMapPage(BonePage page, BoneMapSection face)
    {
        var mirrorView = _configuration.EditorConfiguration.BoneMapMirrorView;
        if (Im.Checkbox("Mirror view"u8, ref mirrorView))
        {
            _configuration.EditorConfiguration.BoneMapMirrorView = mirrorView;
            _configuration.Save();
        }
        CtrlHelper.AddHoverText("Show the character's left side on the left, as in a mirror.\nOff: as seen from the front.");

        //mirror editing writes a left bone's twin too: the map leaves the twins' dots out and shows bones without a dot in their place
        var mirrorEdit = MirrorEditMap;
        var area = Vector2.Max(Im.ContentRegion.Available, Vector2.One);
        List<BoneMapPlacement> placements;
        bool anyShown;
        if (page == BonePage.Face)
        {
            placements = BoneMapLayout.FaceLayout(face, area);
            anyShown = BoneMapLayout.PageBones(face, mirrorEdit).Any(IsShown);
        }
        else
        {
            var (armor, hands, toes, groin, tail) = BoneMapLayout.Extras(_isShown, mirrorEdit);
            placements = BoneMapLayout.Layout(area, 8 * ImGuiHelpers.GlobalScale, armor, hands, toes, groin, tail);
            anyShown = (mirrorEdit ? MirrorEditBodyPageBones : BodyPageBones).Any(IsShown);
        }

        if (!anyShown)
        {
            Im.TextWrapped(MissingBonesHint("This skeleton has none of this page's bones. Look under All bones."));
            return;
        }

        _mirrorTwins.Clear();
        foreach (var target in PlanSelectionEdit())
        {
            if (target.Twin != null)
                _mirrorTwins.Add(target.Twin);
        }

        var clicked = _mapView.Draw(placements, area, !mirrorView, _isShown, _isEdited, _parentOf, _isSelected, _boneFocus.SelectedBoneName,
            _isMirrorTwin, out var hovered, mirrorEdit);

        if (hovered != null)
            _boneFocus.Hover(hovered);

        //Shift picks the bones below among this page's dots
        if (clicked)
            ClickBone(hovered, _mapView.DotBones);
    }

    /// <summary> The All bones page: every bone the editor offers, searchable, under a header per family. </summary>
    private void DrawAllBones()
    {
        Im.Item.SetNextWidthFull();
        Im.Input.Text("##BoneSearch"u8, ref _boneSearch, "Search bones..."u8, maxLength: 64);

        IEnumerable<string> bones = _rows.Keys;
        var searching = !string.IsNullOrEmpty(_boneSearch);
        if (searching)
        {
            bones = bones.Where(x => BoneData.GetBoneDisplayName(x).Contains(_boneSearch, StringComparison.OrdinalIgnoreCase)
                || x.Contains(_boneSearch, StringComparison.OrdinalIgnoreCase));
        }

        var groups = BoneMapLayout.BoneGroups(bones, _isEdited, _isFavorite);
        var list = groups.SelectMany(group => group.Bones).ToList();

        //a bone picked on the character that the search hides: drop the search so it can show
        if (_scrollToBone != null && !list.Contains(_scrollToBone) && searching)
        {
            _boneSearch = string.Empty;
            return;
        }

        using var child = Im.Child.Begin("##OtherBonesList"u8, Im.ContentRegion.Available);
        if (!child)
            return;

        if (list.Count == 0)
        {
            Im.TextWrapped("No bones."u8);
            return;
        }

        using var selectableAlign = Im.Style.Push(ImStyleDouble.SelectableTextAlign, new Vector2(0, 0.5f));
        foreach (var (family, familyBones) in groups)
        {
            //a search shows every family it matches open, under its own id so the families' own open state stays as it was
            var hasScrollTarget = _scrollToBone != null && familyBones.Contains(_scrollToBone);
            if (searching || hasScrollTarget)
                Im.Tree.SetNextOpen(true, Condition.Always);

            var edited = familyBones.Count(IsEdited);
            var counts = edited > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{familyBones.Count}, {edited} edited")
                : familyBones.Count.ToString(CultureInfo.InvariantCulture);
            var open = Im.Tree.Header($"{family} ({counts})###{(searching ? "Search" : string.Empty)}{family}");
            if (BoneData.DisplayableFamilies.TryGetValue(family, out var tip) && tip != null)
                CtrlHelper.AddHoverText(tip);

            if (!open)
                continue;

            foreach (var bone in familyBones)
            {
                DrawOtherBoneRow(bone, list);
                if (bone == _scrollToBone)
                    Im.Scroll.SetHereY(0.5f);
            }
        }

        _scrollToBone = null;
    }

    /// <param name="list"> The bones the page shows in every family, for a Shift+click's bones below. </param>
    private void DrawOtherBoneRow(string bone, List<string> list)
    {
        using var id = Im.Id.Push(bone);
        var height = Im.Style.FrameHeight;

        //edited marker
        var markerStart = Im.Cursor.ScreenPosition;
        Im.Dummy(new Vector2(height * 0.5f, height));
        if (IsEdited(bone))
        {
            Im.Window.DrawList.Shape.CircleFilled(markerStart + new Vector2(height * 0.25f, height * 0.5f), height * 0.15f,
                Im.Color.Get(ImGuiColor.CheckMark).ToVector());
            CtrlHelper.AddHoverText("Edited");
        }

        Im.Line.Same();
        FavoriteButton(bone);
        Im.Line.Same();
        if (DrawModdedBoneWarning(bone))
            Im.Line.Same();

        if (Im.Selectable($"{BoneData.GetBoneDisplayName(bone)}##{bone}", _boneFocus.IsSelected(bone), SelectableFlags.None,
                new Vector2(MathF.Max(1, Im.ContentRegion.Available.X), height)))
            ClickBone(bone, list);

        if (Im.Item.Hovered())
        {
            _boneFocus.Hover(bone);
            CtrlHelper.AddHoverText(BoneData.IsIVCSCompatibleBone(bone) ? $"(IVCS Compatible) {bone}" : bone);
        }
    }

    /// <summary> The wrench warning of a bone from a modded skeleton, with its explanation on hover. Returns whether it was drawn. </summary>
    private static bool DrawModdedBoneWarning(string codename)
    {
        if ((!BoneData.IsIVCSCompatibleBone(codename) && BoneData.GetBoneFamily(codename) != BoneData.BoneFamily.Unknown)
            || codename.StartsWith("j_f_"))
            return false;

        using (ImGuiColor.Text.Push(Constants.Colors.Warning))
            UiHelpers.DrawIcon(FontAwesomeIcon.Wrench);

        CtrlHelper.AddHoverText("This is a bone from modded skeleton." +
            "\r\nIMPORTANT: The Customize++ team does not provide support for issues related to these bones." +
            "\r\nThese bones need special clothing and body mods designed specifically for them." +
            "\r\nEven if they are intended for these bones, not all clothing mods will support every bone." +
            "\r\nIf you experience issues, try performing the same actions using posing tools.");
        return true;
    }

    /// <summary> Copy and Import of a bone family's edits, each family the bone list has. </summary>
    private void DrawClipboardPopup()
    {
        using var popup = Im.Popup.Begin("##BoneClipboard"u8);
        if (!popup)
            return;

        var families = _rows.Values.GroupBy(x => BoneData.GetBoneFamily(x.BoneCodeName)).OrderBy(x => (int)x.Key).ToList();
        if (families.Count == 0)
        {
            Im.Text("No bones."u8);
            return;
        }

        using var disabled = Im.Disabled(!_isUnlocked);
        using var table = Im.Table.Begin("##BoneClipboardFamilies"u8, 3, TableFlags.SizingFixedFit);
        if (!table)
            return;

        foreach (var family in families)
        {
            using var id = Im.Id.Push($"{family.Key}");
            Im.Table.NextRow();
            Im.Table.NextColumn();
            Im.Cursor.FrameAlign();
            Im.Text($"{family.Key}");
            if (BoneData.DisplayableFamilies.TryGetValue(family.Key, out var tip) && tip != null)
                CtrlHelper.AddHoverText(tip);

            Im.Table.NextColumn();
            var editedBones = family
                .Where(b => b.Transform != null && b.Transform.IsEdited())
                .Select(b => (b.BoneCodeName, b.Transform))
                .ToList();
            if (UiHelpers.DrawDisabledButton("Copy", Vector2.Zero, "Copy this family's edited bones to the clipboard", editedBones.Count == 0))
            {
                try
                {
                    _pendingClipboardText = Base64Helper.ExportEditedBonesToBase64(editedBones);
                }
                catch (Exception ex)
                {
                    _logger.Error($"Error while copying bone group: {ex}");
                    _popupSystem.ShowPopup(PopupSystem.Messages.ActionError);
                }

                Im.Popup.CloseCurrent();
            }

            Im.Table.NextColumn();
            if (Im.Button("Import"u8))
            {
                var clipboardText = Im.Clipboard.GetUtf16();
                if (!string.IsNullOrEmpty(clipboardText))
                    _pendingImportText = clipboardText;

                Im.Popup.CloseCurrent();
            }
            CtrlHelper.AddHoverText("Apply the bones copied to the clipboard");
        }
    }

    private void ProcessPendingImport()
    {
        if (string.IsNullOrEmpty(_pendingImportText))
            return;

        _logger.Debug("check import text 1: " + _pendingImportText);
        try
        {
            var importedBones = Base64Helper.ImportEditedBonesFromBase64(_pendingImportText);
            if (importedBones != null)
            {
                _editorManager.ExecuteAtomicEdit(() =>
                {
                    foreach (var boneData in importedBones)
                    {
                        _editorManager.ModifyBoneTransform(
                            boneData.BoneCodeName,
                            new BoneTransform
                            {
                                Translation = boneData.Translation,
                                Rotation = boneData.Rotation,
                                Scaling = boneData.Scaling,
                                ChildScaling = boneData.ChildScaling,
                                ChildScalingIndependent = boneData.ChildScalingIndependent,
                                PropagateTranslation = boneData.PropagateTranslation,
                                PropagateRotation = boneData.PropagateRotation,
                                PropagateScale = boneData.PropagateScale
                            }
                        );
                    }
                });
            }
        }
        catch { }
        finally
        {
            _pendingImportText = null;
        }
    }

    private void FlushPendingClipboard()
    {
        if (!string.IsNullOrEmpty(_pendingClipboardText))
        {
            try
            {
                Im.Clipboard.Set(_pendingClipboardText);
                _logger.Debug("copied to clipboard: " + _pendingClipboardText);
            }
            catch (Exception ex)
            {
                _logger.Debug($"Could not copy bone editor data to clipboard: {ex}");
            }
            _pendingClipboardText = null;
        }
    }
}
