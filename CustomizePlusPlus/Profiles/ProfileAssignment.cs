using CustomizePlusPlus.Profiles.Enums;
using Penumbra.GameData.Enums;

namespace CustomizePlusPlus.Profiles;

/// <summary> The rules behind a profile's "Applies to" switch, its character statuses and the "Add character" menu. </summary>
public static class ProfileAssignment
{
    /// <summary> Who a profile applies to: the characters it lists, or one of the two default roles. </summary>
    public enum AppliesTo
    {
        /// <summary> Only the characters listed on the profile. </summary>
        Characters,

        /// <summary> Whichever character the player is logged in as (<see cref="ProfileManager.DefaultLocalPlayerProfile"/>). </summary>
        LocalPlayer,

        /// <summary> Every player and retainer no other profile applies to (<see cref="ProfileManager.DefaultProfile"/>). </summary>
        AllPlayers,
    }

    /// <summary> Why a profile can't switch to another "Applies to" mode; every reason that applies is set. </summary>
    [Flags]
    public enum SwitchBlock
    {
        /// <summary> The switch can be made, or picks the mode the profile already has. </summary>
        None = 0,

        /// <summary> The profile itself is enabled. </summary>
        ProfileEnabled = 1 << 0,

        /// <summary> Another enabled profile holds the "Any character I log in as" role. </summary>
        LocalPlayerHolderEnabled = 1 << 1,

        /// <summary> Another enabled profile holds the "All players and retainers" role. </summary>
        AllPlayersHolderEnabled = 1 << 2,
    }

    /// <summary> What a profile does to one character it applies to. </summary>
    public enum CharacterState
    {
        /// <summary> The profile is disabled. </summary>
        ProfileOff,

        /// <summary> The profile is the one applied to the character. </summary>
        Applied,

        /// <summary> The template editor's preview profile is applied instead. </summary>
        EditorPreview,

        /// <summary> A plugin's temporary profile is applied instead. </summary>
        TemporaryProfile,

        /// <summary> Another profile is applied instead. </summary>
        Overridden,

        /// <summary> No profile applies right now, for example in the lobby or for a pet whose owner isn't the logged-in character. </summary>
        NotApplied,
    }

    /// <summary> The groups of the "Add character" menu's nearby list. </summary>
    public enum PickerGroup
    {
        /// <summary> Not offered: profiles ignore it. </summary>
        None,
        Players,

        /// <summary> Retainers, and minions, mounts and the like owned by the logged-in character. </summary>
        Yours,
        Npcs,
    }

    /// <summary> The mode a profile shows. A profile holding both roles (possible with the old checkboxes) shows the first. </summary>
    public static AppliesTo CurrentMode(bool holdsLocalPlayerRole, bool holdsAllPlayersRole)
        => holdsLocalPlayerRole ? AppliesTo.LocalPlayer : holdsAllPlayersRole ? AppliesTo.AllPlayers : AppliesTo.Characters;

    /// <summary>
    /// Whether a profile can switch to <paramref name="target"/>. A role can only be given or taken while this profile
    /// and the other profile holding it are both disabled. Switching takes every role the profile holds that the target
    /// doesn't need, so a profile holding both roles touches both.
    /// </summary>
    /// <param name="otherLocalPlayerHolderEnabled"> Another profile holds the "Any character I log in as" role and is enabled. </param>
    /// <param name="otherAllPlayersHolderEnabled"> Another profile holds the "All players and retainers" role and is enabled. </param>
    public static SwitchBlock CanSwitch(AppliesTo target, bool holdsLocalPlayerRole, bool holdsAllPlayersRole, bool profileEnabled,
        bool otherLocalPlayerHolderEnabled, bool otherAllPlayersHolderEnabled)
    {
        var touchesLocalPlayer = holdsLocalPlayerRole != (target == AppliesTo.LocalPlayer);
        var touchesAllPlayers = holdsAllPlayersRole != (target == AppliesTo.AllPlayers);
        if (!touchesLocalPlayer && !touchesAllPlayers)
            return SwitchBlock.None;

        var block = SwitchBlock.None;
        if (profileEnabled)
            block |= SwitchBlock.ProfileEnabled;
        if (touchesLocalPlayer && otherLocalPlayerHolderEnabled)
            block |= SwitchBlock.LocalPlayerHolderEnabled;
        if (touchesAllPlayers && otherAllPlayersHolderEnabled)
            block |= SwitchBlock.AllPlayersHolderEnabled;
        return block;
    }

    /// <summary> What a profile does to a character. </summary>
    /// <param name="profileEnabled"> The profile is enabled. </param>
    /// <param name="first">
    /// The profile applied to the character, the first from <see cref="ProfileManager.GetEnabledProfilesByActor"/>: whether it is
    /// this profile, and its type. Null when none applies.
    /// </param>
    public static CharacterState Status(bool profileEnabled, (bool IsThisProfile, ProfileType Type)? first)
    {
        if (!profileEnabled)
            return CharacterState.ProfileOff;

        if (first is not { } applied)
            return CharacterState.NotApplied;

        if (applied.IsThisProfile)
            return CharacterState.Applied;

        return applied.Type switch
        {
            ProfileType.Editor => CharacterState.EditorPreview,
            ProfileType.Temporary => CharacterState.TemporaryProfile,
            _ => CharacterState.Overridden,
        };
    }

    /// <summary> The nearby-list group of an identifier; owned ones only when the logged-in character owns them, since profiles ignore the rest. </summary>
    public static PickerGroup GroupOf(IdentifierType type, bool ownedByLocalPlayer)
        => type switch
        {
            IdentifierType.Player => PickerGroup.Players,
            IdentifierType.Retainer => PickerGroup.Yours,
            IdentifierType.Owned => ownedByLocalPlayer ? PickerGroup.Yours : PickerGroup.None,
            IdentifierType.Npc => PickerGroup.Npcs,
            _ => PickerGroup.None,
        };
}
