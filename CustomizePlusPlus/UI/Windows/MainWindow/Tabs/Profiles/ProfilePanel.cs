using CustomizePlusPlus.Configuration.Data;
using CustomizePlusPlus.Core.Data;
using CustomizePlusPlus.Core.Helpers;
using CustomizePlusPlus.Game.Services;
using CustomizePlusPlus.GameData.Extensions;
using CustomizePlusPlus.Profiles;
using CustomizePlusPlus.Profiles.Data;
using CustomizePlusPlus.Profiles.Events;
using CustomizePlusPlus.Templates;
using CustomizePlusPlus.Templates.Events;
using CustomizePlusPlus.UI.Windows.Controls;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using LinkUi;
using Penumbra.GameData.Actors;
using Penumbra.GameData.Interop;
using AppliesTo = CustomizePlusPlus.Profiles.ProfileAssignment.AppliesTo;
using CharacterState = CustomizePlusPlus.Profiles.ProfileAssignment.CharacterState;
using ImGui = Dalamud.Bindings.ImGui.ImGui;
using SwitchBlock = CustomizePlusPlus.Profiles.ProfileAssignment.SwitchBlock;

namespace CustomizePlusPlus.UI.Windows.MainWindow.Tabs.Profiles;

public partial class ProfilePanel : IPanel, IDisposable
{
    private const string LocalPlayerHelp = "Whether the templates in this profile should be applied to any character you are currently logged in with.\nTakes priority over the next option for said character.\nThis setting cannot be applied to multiple profiles.";
    private const string AllPlayersHelp = "Whether the templates in this profile are applied to all players and retainers without a specific profile.\nThis setting cannot be applied to multiple profiles.";

    private static readonly string[] AppliesToLabels =
    [
        "Characters##appliesTo",
        "Any character I log in as##appliesTo",
        "All players and retainers##appliesTo",
    ];

    // private readonly ProfileFileSystemSelector _selector;
    private readonly ProfileFileSystem _fileSystem;
    private readonly ProfileManager _manager;
    private readonly PluginConfiguration _configuration;
    private readonly TemplateCombo _templateCombo;
    private readonly TemplateEditorManager _templateEditorManager;
    private readonly ActorAssignmentUi _actorAssignmentUi;
    private readonly ActorManager _actorManager;
    private readonly ActorObjectManager _objectManager;
    private readonly GameObjectService _gameObjectService;
    private readonly TemplateEditorEvent _templateEditorEvent;
    private readonly ProfileChanged _profileChanged;
    private readonly TemplateChanged _templateChanged;
    private readonly PopupSystem _popupSystem;
    private readonly Logger _logger;
    private readonly MultiProfilePanel _multiProfilePanel;

    private string? _newName;
    private int? _newPriority;
    private Profile? _changedProfile;

    private Action? _endAction;

    private int _dragIndex = -1;

    public ReadOnlySpan<byte> Id
        => "ProfilePanel"u8;

    public bool Collapsed
        => false;

    public ProfilePanel(
        ProfileFileSystem fileSystem,
        ProfileManager manager,
        PluginConfiguration configuration,
        TemplateCombo templateCombo,
        TemplateEditorManager templateEditorManager,
        ActorAssignmentUi actorAssignmentUi,
        ActorManager actorManager,
        ActorObjectManager objectManager,
        GameObjectService gameObjectService,
        TemplateEditorEvent templateEditorEvent,
        ProfileChanged profileChanged,
        TemplateChanged templateChanged,
        PopupSystem popupSystem,
        Logger logger,
        MultiProfilePanel multiProfilePanel)
    {
        _fileSystem = fileSystem;
        _manager = manager;
        _configuration = configuration;
        _templateCombo = templateCombo;
        _templateEditorManager = templateEditorManager;
        _actorAssignmentUi = actorAssignmentUi;
        _actorManager = actorManager;
        _objectManager = objectManager;
        _gameObjectService = gameObjectService;
        _templateEditorEvent = templateEditorEvent;
        _profileChanged = profileChanged;
        _templateChanged = templateChanged;
        _popupSystem = popupSystem;
        _logger = logger;
        _multiProfilePanel = multiProfilePanel;

        //any profile or template change can move bones between the list's rows
        _profileChanged.Subscribe(OnProfileChangedForStack, ProfileChanged.Priority.ProfilePanel);
        _templateChanged.Subscribe(OnTemplateChangedForStack, TemplateChanged.Priority.ProfilePanel);
    }

    public void Dispose()
    {
        _profileChanged.Unsubscribe(OnProfileChangedForStack);
        _templateChanged.Unsubscribe(OnTemplateChangedForStack);
    }

    private Profile Selection
        => (Profile)_fileSystem.Selection.Selection!.Value;

    public void Draw()
    {
        if (_fileSystem.Selection.OrderedNodes.Count > 1)
        {
            _multiProfilePanel.Draw();
            return;
        }

        DrawPanel();
    }

    private void DrawPanel()
    {
        if (_fileSystem.Selection.Selection is null)
            return;

        DrawBasicSettings();

        using (var disabled = Im.Disabled(Selection.IsWriteProtected))
        {
            DrawAppliesToArea();

            Im.Separator();

            DrawTemplateArea();
        }
    }

    private void DrawBasicSettings()
    {
        DrawEnabledControl();
        DrawProfileNameControl();
        DrawPriorityControl();
    }

    private void DrawEnabledControl()
    {
        var enabled = Selection.Enabled;
        Ui.PropertyRow("Enabled");
        using (Im.Disabled(_templateEditorManager.IsEditorActive || _templateEditorManager.IsEditorPaused))
        {
            if (Ui.Checkbox("##Enabled", ref enabled))
                _manager.SetEnabled(Selection, enabled);
        }

        Ui.HelpTip("Whether the templates in this profile should be applied at all.");
    }

    private void DrawProfileNameControl()
    {
        if (_configuration.UISettings.IncognitoMode)
        {
            Ui.PropertyRow("Profile Name");
            Im.Text(Selection.Incognito);
            return;
        }

        using var disabled = Im.Disabled(Selection.IsWriteProtected);
        var name = _newName ?? Selection.Name;
        if (Ui.LabeledInput("Profile Name", "##ProfileName", ref name, 128))
        {
            _newName = name;
            _changedProfile = Selection;
        }

        if (Im.Item.DeactivatedAfterEdit && _changedProfile != null)
        {
            _manager.Rename(_changedProfile, name);
            _newName = null;
            _changedProfile = null;
        }
    }

    private void DrawPriorityControl()
    {
        using var disabled = Im.Disabled(Selection.IsWriteProtected);
        var priority = _newPriority ?? Selection.Priority;

        Ui.PropertyRow("Priority");
        Im.Item.SetNextWidth(90 * ImGuiHelpers.GlobalScale);
        if (Im.Input.Scalar("##Priority"u8, ref priority, "%d"u8, 0, 0))
        {
            _newPriority = priority;
            _changedProfile = Selection;
        }

        if (Im.Item.DeactivatedAfterEdit && _changedProfile != null)
        {
            _manager.SetPriority(_changedProfile, priority);
            _newPriority = null;
            _changedProfile = null;
        }

        Ui.HelpTip(
            "Profiles with a higher number here take precedence before profiles with a lower number.\nThat means if two or more profiles affect same character, profile with higher priority will be applied to that character.");
    }

    private void ExportToClipboard()
    {
        try
        {
            Im.Clipboard.Set(Base64Helper.ExportProfileToBase64(Selection));
            _popupSystem.ShowPopup(PopupSystem.Messages.ClipboardDataNotLongTerm);
        }
        catch (Exception ex)
        {
            _logger.Error($"Could not copy data from profile {Selection.UniqueId} to clipboard: {ex}");
            _popupSystem.ShowPopup(PopupSystem.Messages.ActionError);
        }
    }

    private void DrawAppliesToArea()
    {
        var holdsLocalPlayer = _manager.DefaultLocalPlayerProfile == Selection;
        var holdsAllPlayers = _manager.DefaultProfile == Selection;
        var mode = ProfileAssignment.CurrentMode(holdsLocalPlayer, holdsAllPlayers);

        Ui.PropertyRow("Applies to");
        DrawAppliesToSwitch(mode, holdsLocalPlayer, holdsAllPlayers);

        //the switch may have changed the roles this frame
        holdsLocalPlayer = _manager.DefaultLocalPlayerProfile == Selection;
        holdsAllPlayers = _manager.DefaultProfile == Selection;
        mode = ProfileAssignment.CurrentMode(holdsLocalPlayer, holdsAllPlayers);
        if (holdsLocalPlayer && holdsAllPlayers)
            Ui.HintWrapped("This profile also applies to all players and retainers (both roles were set with the old checkboxes). Picking a mode keeps only that one.");

        switch (mode)
        {
            case AppliesTo.Characters:
                DrawCharacterListArea();
                break;
            case AppliesTo.LocalPlayer:
                Ui.HintWrapped("Applies to whichever character you are logged in as. A profile that lists that character comes first; this one comes before \"All players and retainers\".");
                DrawCurrentPlayerStatus();
                break;
            case AppliesTo.AllPlayers:
                Ui.HintWrapped("Applies to every player and retainer that no other enabled profile applies to.");
                break;
        }
    }

    private void DrawAppliesToSwitch(AppliesTo mode, bool holdsLocalPlayer, bool holdsAllPlayers)
    {
        var localPlayerHolder = _manager.DefaultLocalPlayerProfile;
        var allPlayersHolder = _manager.DefaultProfile;
        var otherLocalPlayerHolderEnabled = localPlayerHolder != null && localPlayerHolder != Selection && localPlayerHolder.Enabled;
        var otherAllPlayersHolderEnabled = allPlayersHolder != null && allPlayersHolder != Selection && allPlayersHolder.Enabled;

        //the segments wrap under the first one when the row is too narrow
        var wrapX = ImGui.GetCursorPosX();
        AppliesTo? picked = null;
        for (var i = 0; i < AppliesToLabels.Length; ++i)
        {
            var target = (AppliesTo)i;
            if (i > 0)
                SameLineOrWrap(ImGui.CalcTextSize(AppliesToLabels[i].Split("##")[0]).X + ImGui.GetStyle().FramePadding.X * 2, wrapX);

            var block = ProfileAssignment.CanSwitch(target, holdsLocalPlayer, holdsAllPlayers, Selection.Enabled,
                otherLocalPlayerHolderEnabled, otherAllPlayersHolderEnabled);
            var on = mode == target;
            if (Ui.ToggleButton(AppliesToLabels[i], ref on, !Selection.IsWriteProtected && block == SwitchBlock.None))
                picked = target;
            Ui.Tooltip(AppliesToTooltip(target, block, localPlayerHolder, allPlayersHolder));
        }

        if (picked is not { } newMode)
            return;

        //only the roles that change are set, so picking the current mode does nothing
        //(unless the profile holds both roles, then it keeps the picked one)
        var wantsLocalPlayer = newMode == AppliesTo.LocalPlayer;
        if (wantsLocalPlayer != holdsLocalPlayer)
            _manager.SetDefaultLocalPlayerProfile(wantsLocalPlayer ? Selection : null);

        var wantsAllPlayers = newMode == AppliesTo.AllPlayers;
        if (wantsAllPlayers != holdsAllPlayers)
            _manager.SetDefaultProfile(wantsAllPlayers ? Selection : null);
    }

    private string AppliesToTooltip(AppliesTo target, SwitchBlock block, Profile? localPlayerHolder, Profile? allPlayersHolder)
    {
        var text = target switch
        {
            AppliesTo.LocalPlayer => LocalPlayerHelp,
            AppliesTo.AllPlayers => AllPlayersHelp,
            _ => "Applies only to the characters listed below.",
        };

        if (Selection.IsWriteProtected)
            return $"{text}\n\nThis profile is write protected.";

        if (block == SwitchBlock.None)
            return text;

        text += "\n\nCan only be changed when both this profile and the profile holding the role are disabled:";
        if (block.HasFlag(SwitchBlock.ProfileEnabled))
            text += "\n- turn this profile off";
        if (block.HasFlag(SwitchBlock.LocalPlayerHolderEnabled) && localPlayerHolder != null)
            text += $"\n- turn off \"{ProfileName(localPlayerHolder)}\", which applies to any character you log in as";
        if (block.HasFlag(SwitchBlock.AllPlayersHolderEnabled) && allPlayersHolder != null)
            text += $"\n- turn off \"{ProfileName(allPlayersHolder)}\", which applies to all players and retainers";
        return text;
    }

    private static void SameLineOrWrap(float nextWidth, float wrapX)
    {
        Im.Line.SameInner();
        if (Im.ContentRegion.Available.X >= nextWidth)
            return;

        Im.Line.New();
        ImGui.SetCursorPosX(wrapX);
    }

    private string ProfileName(Profile profile)
        => _configuration.UISettings.IncognitoMode ? profile.Incognito : profile.Name;

    private string CharacterName(ActorIdentifier character)
        => _configuration.UISettings.IncognitoMode ? "Incognito" : $"{character.ToNameWithoutOwnerName()}{character.TypeToString()}";

    private void DrawCharacterListArea()
    {
        var profile = Selection;
        var characters = profile.Characters;
        if (characters.Count == 0)
        {
            Ui.Hint("No characters yet. Add one below.");
        }
        else
        {
            //capped like the old table, so a long list can't push the templates out of view
            var rows = Math.Min(characters.Count, 8);
            var height = rows * Im.Style.FrameHeightWithSpacing - Im.Style.ItemSpacing.Y;
            using var child = Im.Child.Begin("##characters"u8, new Vector2(Im.ContentRegion.Available.X, height));
            if (child)
            {
                var keyValid = _configuration.UISettings.DeleteModifier.IsActive();
                var tt = keyValid
                    ? "Remove this character from the profile."
                    : $"Remove this character from the profile.\nHold {_configuration.UISettings.DeleteModifier} to remove.";

                for (var idx = 0; idx < characters.Count; ++idx)
                {
                    var character = characters[idx];
                    using var id = Im.Id.Push(idx);
                    if (Ui.IconButton("##remove", FontAwesomeIcon.Trash, tt, keyValid && !profile.IsWriteProtected, danger: true))
                        _endAction = () => _manager.DeleteCharacter(profile, character);

                    Im.Line.Same();
                    Im.Cursor.FrameAlign();
                    Im.Text(CharacterName(character));
                    DrawCharacterStatus(character, true);
                }
            }
        }

        if (Ui.IconTextButton(FontAwesomeIcon.Plus, "Add character", enabled: !profile.IsWriteProtected))
            OpenAddCharacterMenu();
        DrawAddCharacterMenu(profile);

        _endAction?.Invoke();
        _endAction = null;
    }

    private void DrawCurrentPlayerStatus()
    {
        var player = _actorManager.GetCurrentPlayer();
        Ui.PropertyRow("You");
        if (!player.IsValid)
        {
            Ui.Muted("not logged in");
            return;
        }

        Im.Text(CharacterName(player));
        //which profile wins does not depend on priority here: a profile listing the character always comes first
        DrawCharacterStatus(player, false);
    }

    /// <summary> What the selected profile does to the character, right-aligned on the current row. </summary>
    private void DrawCharacterStatus(ActorIdentifier character, bool showPriority)
    {
        var (first, several) = AppliedProfile(character);
        var state = ProfileAssignment.Status(Selection.Enabled, first == null ? null : (first == Selection, first.ProfileType));
        var p = Theme.Current.Palette;
        var (icon, colour, text, tooltip) = state switch
        {
            CharacterState.ProfileOff => (FontAwesomeIcon.PowerOff, p.Muted, "profile is off", null),
            CharacterState.Applied => (FontAwesomeIcon.Check, p.Success, "applied",
                several ? "Several profiles are trying to affect this character. This profile is being applied." : null),
            CharacterState.EditorPreview => (FontAwesomeIcon.Edit, p.Info, "template editor preview",
                "The template editor is previewing a template on this character. This profile will not be applied while the editor is open."),
            CharacterState.TemporaryProfile => (FontAwesomeIcon.Lock, p.Error, "a plugin's temporary profile is applied instead",
                "This character is being affected by temporary profile set by external plugin. This profile will not be applied!"),
            CharacterState.Overridden => (FontAwesomeIcon.ExclamationTriangle, p.Warning,
                showPriority
                    ? $"overridden by \"{ProfileName(first!)}\" (priority {first!.Priority})"
                    : $"overridden by \"{ProfileName(first!)}\"",
                "Several profiles are trying to affect this character. This profile will not be applied!"),
            _ => (FontAwesomeIcon.Minus, p.Muted, "not applied right now",
                "No profile applies to this character right now, for example on the character select screen, or for a minion or mount of another of your characters."),
        };

        var spacing = Im.Style.ItemInnerSpacing.X;
        float iconWidth;
        using (Fonts.Icons())
            iconWidth = ImGui.CalcTextSize(icon.ToIconString()).X;
        var fullWidth = iconWidth + spacing + ImGui.CalcTextSize(text).X;

        //room between the name and the row's right end; when the text doesn't fit, only the icon shows and the text moves into the tooltip
        var rowRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        var room = rowRight - ImGui.GetItemRectMax().X - ImGui.GetStyle().ItemSpacing.X;
        var iconOnly = fullWidth > room;
        if (iconOnly)
            tooltip = tooltip == null ? text : $"{text}\n\n{tooltip}";

        Ui.AlignRight(iconOnly ? iconWidth : fullWidth);
        ImGui.BeginGroup();
        Ui.Icon(icon, colour);
        if (!iconOnly)
        {
            ImGui.SameLine(0, spacing);
            ImGui.TextColored(colour, text);
        }

        ImGui.EndGroup();
        if (tooltip != null)
            Ui.Tooltip(tooltip);
    }
}
