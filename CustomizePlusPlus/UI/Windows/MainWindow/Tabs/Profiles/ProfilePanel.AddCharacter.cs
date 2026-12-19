using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using LinkUi;
using Penumbra.GameData.Actors;
using PickerGroup = CustomizePlusPlus.Profiles.ProfileAssignment.PickerGroup;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Profiles;

public partial class ProfilePanel
{
    /// <summary> The objects around the player when the menu opened, as permanent identifiers, by group and then name. </summary>
    private readonly List<(ActorIdentifier Identifier, string Name, PickerGroup Group)> _nearby = new();

    private string _nearbySearch = string.Empty;
    private bool _showOtherCharacter;

    private void OpenAddCharacterMenu()
    {
        _nearbySearch = string.Empty;
        RefreshNearby();
        Im.Popup.Open("##addCharacter"u8);
    }

    /// <summary> Snapshot of what the object manager knows; it brings itself up to date when enumerated. </summary>
    private void RefreshNearby()
    {
        _nearby.Clear();
        var seen = new HashSet<ActorIdentifier>();
        foreach (var (identifier, _) in _objectManager)
        {
            if (!identifier.IsValid)
                continue;

            var group = ProfileAssignment.GroupOf(identifier.Type, identifier.IsOwnedByLocalPlayer());
            if (group == PickerGroup.None)
                continue;

            //NPCs differ by object index until it is dropped, so several of one kind show once
            var permanent = Permanent(identifier);
            if (seen.Add(permanent))
                _nearby.Add((permanent, $"{permanent.ToNameWithoutOwnerName()}{permanent.TypeToString()}", group));
        }

        _nearby.Sort((a, b) => a.Group != b.Group
            ? a.Group.CompareTo(b.Group)
            : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
    }

    private static ActorIdentifier Permanent(ActorIdentifier identifier)
        => identifier.CreatePermanent().WithoutIndex();

    private static bool IsAssigned(Profile profile, ActorIdentifier identifier)
        => profile.Characters.Any(x => identifier.MatchesIgnoringOwnership(x));

    private void DrawAddCharacterMenu(Profile profile)
    {
        //the size constraint is only set while the popup is open, so it can't land on another window
        if (!Im.Popup.IsOpen("##addCharacter"u8))
            return;

        var width = 380 * ImGuiHelpers.GlobalScale;
        Im.Window.SetNextSizeConstraints(new Vector2(width, 0), new Vector2(width, float.MaxValue));
        using var popup = Im.Popup.Begin("##addCharacter"u8);
        if (!popup)
            return;

        var incognito = _configuration.UISettings.IncognitoMode;

        var player = _actorManager.GetCurrentPlayer();
        using (Im.Id.Push("you"u8))
        {
            if (player.IsValid)
                DrawPick(profile, $"You: {ShownName(Permanent(player), incognito)}", Permanent(player), null);
            else
                DrawPick(profile, "You: not logged in", ActorIdentifier.Invalid, null);
        }

        //a GPose or screen actor stands for a real one; profiles apply to that one
        var (target, _) = _gameObjectService.GetTrueActorForSpecialTypeActor(_objectManager.TargetData.Identifier);
        using (Im.Id.Push("target"u8))
        {
            if (!target.IsValid)
                DrawPick(profile, "Target: none", ActorIdentifier.Invalid, null);
            else if (ProfileAssignment.GroupOf(target.Type, target.IsOwnedByLocalPlayer()) == PickerGroup.None)
                DrawPick(profile, $"Target: {(incognito ? target.Incognito(null) : target.ToName())}", ActorIdentifier.Invalid,
                    "Profiles can't apply to this target.");
            else
                DrawPick(profile, $"Target: {ShownName(Permanent(target), incognito)}", Permanent(target), null);
        }

        Im.Separator();
        Ui.SearchBox("##nearbySearch", ref _nearbySearch, "Search nearby");
        using (var child = Im.Child.Begin("##nearby"u8, new Vector2(0, 220 * ImGuiHelpers.GlobalScale)))
        {
            if (child)
                DrawNearby(profile, incognito);
        }

        Im.Separator();
        if (Im.Selectable("Other..."u8, _showOtherCharacter, SelectableFlags.NoAutoClosePopups))
            _showOtherCharacter = !_showOtherCharacter;
        if (_showOtherCharacter)
            DrawOtherCharacter(profile);
    }

    private void DrawNearby(Profile profile, bool incognito)
    {
        var group = PickerGroup.None;
        var shown = 0;
        for (var i = 0; i < _nearby.Count; ++i)
        {
            var entry = _nearby[i];
            var name = incognito ? entry.Identifier.Incognito(null) : entry.Name;
            if (_nearbySearch.Length > 0 && !name.Contains(_nearbySearch, StringComparison.OrdinalIgnoreCase))
                continue;

            if (entry.Group != group)
            {
                group = entry.Group;
                Ui.SectionHeader(group switch
                {
                    PickerGroup.Players => "Players",
                    PickerGroup.Yours => "Yours",
                    _ => "NPCs",
                });
            }

            using var id = Im.Id.Push(i);
            DrawPick(profile, name, entry.Identifier, null);
            ++shown;
        }

        if (shown == 0)
            Ui.Hint(_nearby.Count == 0 ? "Nobody nearby." : "Nothing nearby matches the search.");
    }

    /// <summary> One menu entry: a tick when the profile has it already, then a selectable that adds it. An invalid identifier draws disabled. </summary>
    private void DrawPick(Profile profile, string label, ActorIdentifier identifier, string? disabledTooltip)
    {
        var assigned = identifier.IsValid && IsAssigned(profile, identifier);
        //the tick is drawn transparent when not assigned, so every label starts at the same x
        var p = Theme.Current.Palette;
        Ui.Icon(FontAwesomeIcon.Check, assigned ? p.Success : Vector4.Zero);
        Im.Line.SameInner();

        var enabled = identifier.IsValid && !assigned;
        if (Im.Selectable(label, assigned, enabled ? SelectableFlags.None : SelectableFlags.Disabled))
            _manager.AddCharacter(profile, identifier);

        if (assigned)
            Ui.Tooltip("Already in this profile.");
        else if (disabledTooltip != null)
            Ui.Tooltip(disabledTooltip);
    }

    private string ShownName(ActorIdentifier identifier, bool incognito)
        => incognito ? identifier.Incognito(null) : $"{identifier.ToNameWithoutOwnerName()}{identifier.TypeToString()}";

    /// <summary> The manual entry for characters that aren't around: a name and world, or an NPC by kind. </summary>
    private void DrawOtherCharacter(Profile profile)
    {
        var half = (Im.ContentRegion.Available.X - Im.Style.ItemSpacing.X) / 2;

        _actorAssignmentUi.DrawWorldCombo(half);
        Im.Line.Same();
        _actorAssignmentUi.DrawPlayerInput(half);

        DrawOtherButton(profile, "Player##addPlayer", _actorAssignmentUi.PlayerIdentifier, _actorAssignmentUi.CanSetPlayer);
        Im.Line.SameInner();
        DrawOtherButton(profile, "Retainer##addRetainer", _actorAssignmentUi.RetainerIdentifier, _actorAssignmentUi.CanSetRetainer);
        Im.Line.SameInner();
        DrawOtherButton(profile, "Mannequin##addMannequin", _actorAssignmentUi.MannequinIdentifier, _actorAssignmentUi.CanSetMannequin);

        _actorAssignmentUi.DrawObjectKindCombo(half);
        Im.Line.Same();
        _actorAssignmentUi.DrawNpcInput(half);

        DrawOtherButton(profile, "NPC##addNpc", _actorAssignmentUi.NpcIdentifier, _actorAssignmentUi.CanSetNpc);
    }

    private void DrawOtherButton(Profile profile, string label, ActorIdentifier identifier, bool canSet)
    {
        var assigned = canSet && IsAssigned(profile, identifier);
        if (Ui.IconTextButton(FontAwesomeIcon.Plus, label, assigned ? "Already in this profile." : null, enabled: canSet && !assigned))
        {
            _manager.AddCharacter(profile, identifier);
            Im.Popup.CloseCurrent();
        }
    }
}
