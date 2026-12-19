using System.Text;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Events;
using CustomizePlusPlus.Templates.Data;
using CustomizePlusPlus.Templates.Events;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using LinkUi;
using Penumbra.GameData.Actors;
using AppliesTo = CustomizePlusPlus.Profiles.ProfileAssignment.AppliesTo;
using CharacterState = CustomizePlusPlus.Profiles.ProfileAssignment.CharacterState;
using ImGui = Dalamud.Bindings.ImGui.ImGui;
using ImGuiHoveredFlags = Dalamud.Bindings.ImGui.ImGuiHoveredFlags;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Profiles;

public partial class ProfilePanel
{
    private const int MaxBannerLines = 3;
    private const int MaxTooltipBones = 24;

    /// <summary> What a row of the template list shows in its status column. </summary>
    private enum RowKind
    {
        /// <summary> Unticked: greyed, "off". </summary>
        Off,

        /// <summary> Ticked but without bones: greyed, "no bones". </summary>
        Empty,

        /// <summary> Every bone applies. </summary>
        Applied,

        /// <summary> Later rows take some of its bones. </summary>
        Partial,

        /// <summary> Later rows take all of its bones: greyed. </summary>
        Full,
    }

    private readonly record struct RowStatus(RowKind Kind, string Text, string? TakesText);

    //the resolved rows of _stackProfile's template list; rebuilt only after a profile or template change or a new selection
    private Profile? _stackProfile;
    private bool _stackDirty = true;
    private TemplateStack.Row[] _stackRows = [];
    private RowStatus[] _rowStatuses = [];
    private TemplateStack.Snapshot[] _stackSnapshot = [];

    //the applied profile per character for the current frame, see AppliedProfile
    private readonly Dictionary<ActorIdentifier, (Profile? First, bool Several)> _appliedThisFrame = new();
    private int _appliedFrame = -1;

    private void OnProfileChangedForStack(in ProfileChanged.Arguments arguments)
        => _stackDirty = true;

    private void OnTemplateChangedForStack(in TemplateChanged.Arguments arguments)
    {
        //fires on every frame of a gizmo or slider drag and never changes which bones a template has
        if (arguments.Type is TemplateChanged.Type.UpdatedBone)
            return;

        _stackDirty = true;
    }

    private void RefreshStack(Profile profile)
    {
        //the snapshot check catches changes that came without an event, such as bones pruned on save
        if (!_stackDirty && _stackProfile == profile && TemplateStack.StillMatches(_stackSnapshot, profile.Templates, profile.DisabledTemplates))
            return;

        //cleared first, so a change raised while this runs marks it dirty again
        _stackDirty = false;
        var templates = profile.Templates;
        var layers = new TemplateStack.Layer[templates.Count];
        _stackSnapshot = new TemplateStack.Snapshot[templates.Count];
        for (var i = 0; i < templates.Count; ++i)
        {
            var enabled = !profile.DisabledTemplates.Contains(templates[i].UniqueId);
            layers[i] = new TemplateStack.Layer(templates[i].Bones.Keys, enabled);
            _stackSnapshot[i] = new TemplateStack.Snapshot(templates[i], templates[i].Bones.Count, enabled);
        }

        _stackRows = TemplateStack.Resolve(layers);
        _rowStatuses = new RowStatus[_stackRows.Length];
        for (var i = 0; i < _stackRows.Length; ++i)
            _rowStatuses[i] = DescribeRow(_stackRows[i]);

        _stackProfile = profile;
    }

    private static RowStatus DescribeRow(TemplateStack.Row row)
    {
        if (!row.Enabled)
            return new RowStatus(RowKind.Off, "off", null);

        if (row.BoneCount == 0)
            return new RowStatus(RowKind.Empty, "no bones", null);

        var takes = row.TakenFrom.Count switch
        {
            0 => null,
            1 => $"overrides {row.TakenFrom.First().Value.Count} of {RowNumber(row.TakenFrom.First().Key)}",
            _ => $"overrides {row.TakenFrom.Values.Sum(bones => bones.Count)} of {string.Join(", ", row.TakenFrom.Keys.Select(RowNumber))}",
        };

        if (row.LostCount == 0)
            return new RowStatus(RowKind.Applied, string.Empty, takes);

        var to = row.LostTo.Count == 1 ? RowNumber(row.LostTo.First().Key) : "later templates";
        return row.WonCount == 0
            ? new RowStatus(RowKind.Full, $"all bones to {to}", null)
            : new RowStatus(RowKind.Partial, $"{row.LostCount} of {row.BoneCount} bones to {to}", takes);
    }

    private static string RowNumber(int row)
        => $"#{row + 1:D2}";

    private string TemplateName(Template template)
        => _configuration.UISettings.IncognitoMode ? template.Incognito : template.Name;

    private void DrawTemplateArea()
    {
        var profile = Selection;
        RefreshStack(profile);
        var listGreyed = DrawProfileBanners(profile);
        Ui.HintWrapped("Applied top to bottom: a later template wins every bone it shares with an earlier one.");

        using var table = Im.Table.Begin("TemplateTable"u8, 6, TableFlags.RowBackground | TableFlags.ScrollY);
        if (!table)
            return;

        table.SetupColumn("##del"u8, TableColumnFlags.WidthFixed, Im.Style.FrameHeight);
        table.SetupColumn("##Index"u8, TableColumnFlags.WidthFixed, 30 * ImGuiHelpers.GlobalScale);
        table.SetupColumn("##Enabled"u8, TableColumnFlags.WidthFixed, 30 * ImGuiHelpers.GlobalScale);

        table.SetupColumn("Template"u8, TableColumnFlags.WidthStretch, 0.55f);

        table.SetupColumn("##editbtn"u8, TableColumnFlags.WidthFixed, Im.Style.FrameHeight * 2 + Im.Style.ItemSpacing.X);

        table.SetupColumn("Status"u8, TableColumnFlags.WidthStretch, 0.45f);

        table.HeaderRow();

        var muted = Theme.Current.Palette.Muted;

        //warn: .ToList() might be performance critical at some point
        //the copying via ToList is done because manipulations with .Templates list result in "Collection was modified" exception here
        foreach (var (template, idx) in Selection.Templates.Select((template, idx) => (template, idx)).ToList())
        {
            //a greyed row stays usable: only its text is muted, so it can be ticked, swapped, edited and dragged
            var status = idx < _rowStatuses.Length ? _rowStatuses[idx] : new RowStatus(RowKind.Applied, string.Empty, null);
            var greyed = listGreyed || status.Kind is RowKind.Off or RowKind.Empty or RowKind.Full;

            using var id = Im.Id.Push(idx);
            table.NextColumn();
            var keyValid = _configuration.UISettings.DeleteModifier.IsActive();
            var tt = keyValid
                ? "Remove this template from the profile."
                : $"Remove this template from the profile.\nHold {_configuration.UISettings.DeleteModifier} to remove.";

            if (UiHelpers.DrawIconButton(FontAwesomeIcon.Trash, new Vector2(Im.Style.FrameHeight), tt, !keyValid))
                _endAction = () => _manager.DeleteTemplate(Selection, idx);
            table.NextColumn();
            using (Im.Color.Push(ImGuiColor.Text, muted, greyed))
                Im.Selectable($"#{idx + 1:D2}");
            DrawDragDrop(Selection, idx);

            table.NextColumn();
            var enabled = !Selection.DisabledTemplates.Contains(template.UniqueId);
            if (Im.Checkbox("##EnableCheckbox"u8, ref enabled))
                _manager.ToggleTemplate(Selection, idx);
            UiHelpers.DrawHoverTooltip("Whether this template is applied to the profile.");

            table.NextColumn();

            _templateCombo.Draw(Selection, template, idx);

            DrawDragDrop(Selection, idx);

            //the combo's own popup would inherit a pushed text colour, so the closed combo is dimmed by a veil instead
            if (greyed)
                ImGui.GetWindowDrawList().AddRectFilled(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(),
                    ImGui.GetColorU32(Theme.Current.Palette.Window with { W = 0.5f }), Theme.Current.Metrics.FrameRounding);

            table.NextColumn();

            var disabledCondition = _templateEditorManager.IsEditorActive || template.IsWriteProtected;

            if (UiHelpers.DrawIconButton(FontAwesomeIcon.Edit, new Vector2(Im.Style.FrameHeight), "Open this template in the template editor.", disabledCondition))
                _templateEditorEvent.Invoke(new TemplateEditorEvent.Arguments(TemplateEditorEvent.Type.EditorEnableRequested, template));

            if (disabledCondition)
            {
                //todo: make helper
                Im.Line.Same();
                using var warning = ImGuiColor.Text.Push(Constants.Colors.Warning);
                UiHelpers.DrawIcon(FontAwesomeIcon.ExclamationTriangle);
                UiHelpers.DrawHoverTooltip("This template cannot be edited because it is either write protected or you are already editing one of the templates.");
            }

            table.NextColumn();
            if (idx < _stackRows.Length)
                DrawTemplateStatus(profile, _stackRows[idx], status, listGreyed);
        }

        table.NextColumn();
        table.NextColumn();
        table.NextColumn();
        Im.Cursor.FrameAlign();
        Im.Text("New"u8);
        table.NextColumn();
        _templateCombo.Draw(Selection, null, -1);
        table.NextRow();

        _endAction?.Invoke();
        _endAction = null;
    }

    private void DrawTemplateStatus(Profile profile, TemplateStack.Row row, RowStatus status, bool listGreyed)
    {
        var p = Theme.Current.Palette;
        switch (status.Kind)
        {
            case RowKind.Applied:
                Im.Cursor.FrameAlign();
                Ui.Icon(FontAwesomeIcon.Check, listGreyed ? p.Muted : p.Success);
                if (IsHovered())
                    Ui.Tooltip(row.BoneCount == 1 ? "Its bone is applied." : $"All {row.BoneCount} of its bones are applied.");
                break;
            case RowKind.Partial:
                Ui.Badge(status.Text, listGreyed ? p.Muted : p.Warning);
                if (IsHovered())
                    Ui.Tooltip(BonesTooltip("Later templates take these bones:", profile, row.LostTo));
                break;
            default:
                Im.Cursor.FrameAlign();
                Ui.Muted(status.Text);
                if (status.Kind is RowKind.Full && IsHovered())
                    Ui.Tooltip(BonesTooltip("Later templates take every bone of this one:", profile, row.LostTo));
                break;
        }

        if (status.TakesText == null)
            return;

        Im.Line.Same();
        Im.Cursor.FrameAlign();
        Ui.Muted(status.TakesText);
        if (IsHovered())
            Ui.Tooltip(BonesTooltip("Takes these bones from earlier templates:", profile, row.TakenFrom));
    }

    //the bone lists are only built for the item under the mouse
    private static bool IsHovered()
        => ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled);

    /// <summary> The heading, then per row its number, template name and bone names, a few to a line. </summary>
    private string BonesTooltip(string heading, Profile profile, SortedDictionary<int, List<string>> bonesByRow)
    {
        var text = new StringBuilder(heading);
        foreach (var (row, bones) in bonesByRow)
        {
            var name = row < profile.Templates.Count ? TemplateName(profile.Templates[row]) : string.Empty;
            text.Append("\n\n").Append(RowNumber(row)).Append(' ').Append(name).Append(" (").Append(bones.Count).Append("):");
            var listed = Math.Min(bones.Count, MaxTooltipBones);

            for (var i = 0; i < listed; ++i)
                text.Append(i % 4 == 0 ? "\n    " : ", ").Append(BoneData.GetBoneDisplayName(bones[i]));
            if (listed < bones.Count)
                text.Append("\n    and ").Append(bones.Count - listed).Append(" more");
        }

        return text.ToString();
    }

    /// <summary>
    /// The banners above the template list: the profile is off, the template editor's preview wins, or other profiles win
    /// for the profile's characters. True when the profile applies to none of them, so the whole list is greyed.
    /// </summary>
    private bool DrawProfileBanners(Profile profile)
    {
        if (!profile.Enabled)
        {
            Ui.Banner("##profileOff", Severity.Info, "This profile is off.");
            return true;
        }

        //all players and retainers: no banner, even when the profile also holds the other role
        if (_manager.DefaultProfile == profile)
            return false;

        var mode = ProfileAssignment.CurrentMode(_manager.DefaultLocalPlayerProfile == profile, false);
        if (mode == AppliesTo.Characters && profile.Characters.Count == 0)
        {
            Ui.Banner("##profileLoses", Severity.Warning, "No characters are assigned, so this profile applies to nobody.");
            return true;
        }

        //logged out (title or character select) nothing applies to anyone, which says nothing about this profile
        var player = _actorManager.GetCurrentPlayer();
        if (!player.IsValid)
            return false;

        var applies = false;
        var editorPreview = false;
        List<string>? lines = null;
        if (mode == AppliesTo.LocalPlayer)
        {
            Consider(player);
        }
        else
        {
            for (var i = 0; i < profile.Characters.Count; ++i)
                Consider(profile.Characters[i]);
        }

        if (editorPreview)
            Ui.Banner("##profileEditor", Severity.Info, "The template editor's preview is applied while you edit.");

        if (lines != null)
        {
            var shown = lines.Count > MaxBannerLines ? lines.Take(MaxBannerLines).Append($"and {lines.Count - MaxBannerLines} more.") : lines;
            Ui.Banner("##profileLoses", Severity.Warning, string.Join("\n", shown));
        }

        //the editor's preview only stands in while the editor is open, so it doesn't grey the list
        return !applies && !editorPreview;

        void Consider(ActorIdentifier character)
        {
            var (first, _) = AppliedProfile(character);
            var state = ProfileAssignment.Status(true, first == null ? null : (first == profile, first.ProfileType));
            switch (state)
            {
                case CharacterState.Applied:
                    applies = true;
                    break;
                case CharacterState.EditorPreview:
                    editorPreview = true;
                    break;
                case CharacterState.Overridden:
                    //for "Any character I log in as" a profile listing the character wins whatever the priority
                    (lines ??= []).Add(mode == AppliesTo.Characters
                        ? $"\"{ProfileName(first!)}\" (priority {first!.Priority}) is applied to {CharacterName(character)} instead."
                        : $"\"{ProfileName(first!)}\" is applied to {CharacterName(character)} instead.");
                    break;
                case CharacterState.TemporaryProfile:
                    (lines ??= []).Add($"A plugin's temporary profile is applied to {CharacterName(character)} instead.");
                    break;
                default:
                    (lines ??= []).Add($"Nothing is applied to {CharacterName(character)} right now.");
                    break;
            }
        }
    }

    /// <summary>
    /// The profile applied to a character and whether several compete for it, looked up once a frame and shared by the
    /// character rows and the banners.
    /// </summary>
    private (Profile? First, bool Several) AppliedProfile(ActorIdentifier character)
    {
        var frame = ImGui.GetFrameCount();
        if (frame != _appliedFrame)
        {
            _appliedThisFrame.Clear();
            _appliedFrame = frame;
        }

        if (_appliedThisFrame.TryGetValue(character, out var applied))
            return applied;

        Profile? first = null;
        var several = false;
        foreach (var candidate in _manager.GetEnabledProfilesByActor(character))
        {
            if (first != null)
            {
                several = true;
                break;
            }

            first = candidate;
        }

        return _appliedThisFrame[character] = (first, several);
    }

    private void DrawDragDrop(Profile profile, int index)
    {
        const string dragDropLabel = "TemplateDragDrop";
        using (var target = Im.DragDrop.Target())
        {
            if (target.Success && UiHelpers.IsDragDropPayload(dragDropLabel))
            {
                if (_dragIndex >= 0)
                {
                    var idx = _dragIndex;
                    _endAction = () => _manager.MoveTemplate(profile, idx, index);
                }

                _dragIndex = -1;
            }
        }

        using (var source = Im.DragDrop.Source())
        {
            if (source)
            {
                Im.Text($"Moving template #{index + 1:D2}...");
                if (source.SetPayload("TemplateDragDrop"u8))
                {
                    _dragIndex = index;
                }
            }
        }
    }
}
